using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

internal sealed class Warp : IDisposable
{
    internal const string ConnectedMessage = "Фильтр + WARP подключен";
    private static readonly string Bundle = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "warp");
    private static readonly string Executable = Path.Combine(Bundle, "usque.exe");
    private static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string LocalDirectory = Path.Combine(Program.LocalDataDirectory, "warp");
    private static readonly string PreviousLocalDirectory = Path.Combine(AppData, "Omnissiah Darktide Local");
    private static readonly string PreviousLocalConfig = Path.Combine(PreviousLocalDirectory, "warp-masque.dpapi");
    private static readonly string LegacyDirectory = Path.Combine(AppData, "Omnissiah Darktide");
    private static readonly string LegacyConfig = Path.Combine(LegacyDirectory, "warp-masque.json");
    private static readonly string LegacyProtectedConfig = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.MyDocuments), "Omnissiah Darktide Local", "warp-masque.dpapi");
    private static readonly string Config = Path.Combine(LocalDirectory, "warp-masque.dpapi");
    private static readonly string RuntimeDirectory = Path.Combine(LocalDirectory, "warp-runtime");
    private readonly string adapterName = "ODWarp" + Guid.NewGuid().ToString("N").Substring(0, 8);
    private readonly OfficialWarp official = new OfficialWarp();
    private readonly List<string> routes = new List<string>();
    private Process tunnel;
    private SafeFileHandle job;
    private string sessionConfig;
    private bool checkAdapter;
    private volatile bool connected;
    private int ipv4Index, ipv6Index;

    public bool Installed { get { return official.Installed || (File.Exists(Executable) && File.Exists(Path.Combine(Bundle, "wintun.dll"))); } }
    public bool UsesOfficialClient { get { return official.Installed; } }
    public bool Registered { get { return File.Exists(Config) || File.Exists(PreviousLocalConfig) || File.Exists(LegacyProtectedConfig) || File.Exists(LegacyConfig); } }
    public bool OwnsConnection { get { return official.OwnsConnection || tunnel != null; } }
    public bool HasOwnedResources { get { return OwnsConnection || job != null || routes.Count != 0 || sessionConfig != null || checkAdapter; } }
    public bool BuiltInNeedsStop { get { return tunnel != null && (tunnel.HasExited || OtherVpnActive()); } }
    private bool ProcessRunning { get { return tunnel != null && !tunnel.HasExited; } }
    private bool Running { get { return ProcessRunning && connected; } }

    public bool OtherVpnActive(bool allowOfficialAdapter = false)
    {
        return ActiveVpnAdapters(allowOfficialAdapter).Any();
    }

    internal IEnumerable<string> ActiveVpnAdapters(bool allowOfficialAdapter = false)
    {
        return NetworkInterface.GetAllNetworkInterfaces().Where(nic =>
            nic.Name != adapterName && nic.OperationalStatus == OperationalStatus.Up &&
            !(allowOfficialAdapter && Regex.IsMatch(nic.Name + " " + nic.Description, @"Cloudflare\s*WARP", RegexOptions.IgnoreCase)) &&
            !Regex.IsMatch(nic.Name + " " + nic.Description, "6to4|Teredo|ISATAP", RegexOptions.IgnoreCase) &&
            (nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel || (int)nic.NetworkInterfaceType == 53 ||
             Regex.IsMatch(nic.Name + " " + nic.Description,
                 "Cloudflare|WireGuard|Wintun|Amnezia|Tailscale|OpenVPN|TAP-Windows|NordLynx|VPN",
                 RegexOptions.IgnoreCase))).Select(nic => nic.Id);
    }

    public Task<string> ConnectOfficial(CancellationToken cancellation)
    {
        return official.Connect(() => OtherVpnActive(true), cancellation);
    }

    public async Task<string> Connect(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (OtherVpnActive()) return "WARP пропущен: обнаружен другой активный VPN.";
        Directory.CreateDirectory(RuntimeDirectory);
        ClearRuntimeConfigs(RuntimeDirectory);
        ClearRuntimeConfigs(Path.Combine(PreviousLocalDirectory, "warp-runtime"));
        ClearRuntimeConfigs(Path.Combine(LegacyDirectory, "warp-runtime"));
        var runtimeConfig = Path.Combine(RuntimeDirectory, "session-" + Guid.NewGuid().ToString("N") + ".json");
        sessionConfig = runtimeConfig;
        try
        {
            await PrepareConfig(runtimeConfig, cancellation);
            cancellation.ThrowIfCancellationRequested();
            return await ConnectTunnel(runtimeConfig, ReadConfig(File.ReadAllBytes(runtimeConfig)), cancellation);
        }
        finally { RemoveSessionConfig(); }
    }

    private void RemoveSessionConfig()
    {
        if (sessionConfig == null) return;
        File.Delete(sessionConfig);
        sessionConfig = null;
    }

    private static void ClearRuntimeConfigs(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var leftover in Directory.EnumerateFiles(directory, "session-*.json"))
            File.Delete(leftover);
    }

    private async Task<string> ConnectTunnel(string runtimeConfig, Dictionary<string, string> config, CancellationToken cancellation)
    {
        var h3 = Address(config, "endpoint_v4", AddressFamily.InterNetwork);
        string h2Value;
        var h2 = config.TryGetValue("endpoint_h2_v4", out h2Value) && !string.IsNullOrWhiteSpace(h2Value)
            ? Address(config, "endpoint_h2_v4", AddressFamily.InterNetwork) : IPAddress.Parse("162.159.198.2");
        Address(config, "ipv4", AddressFamily.InterNetwork);
        Address(config, "ipv6", AddressFamily.InterNetworkV6);

        Exception failure = null;
        try
        {
            foreach (var useHttp2 in new[] { false, true })
            {
                cancellation.ThrowIfCancellationRequested();
                if (OtherVpnActive()) return "WARP пропущен: обнаружен другой активный VPN.";
                StartTunnel(runtimeConfig, useHttp2);
                var wait = Stopwatch.StartNew();
                while (!tunnel.HasExited && !connected && wait.Elapsed < TimeSpan.FromSeconds(11))
                    await Task.Delay(200, cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (Running)
                {
                    if (OtherVpnActive())
                    {
                        await Disconnect(false);
                        return "WARP пропущен: обнаружен другой активный VPN.";
                    }
                    await AddRoutes(useHttp2 ? h2 : h3, cancellation);
                    if (!Running) throw new InvalidOperationException("Соединение MASQUE прервалось при настройке маршрутов.");
                    return ConnectedMessage;
                }
                await Disconnect(false);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) { failure = error; }
        await Disconnect(false);
        if (failure != null) throw new InvalidOperationException(failure.Message, failure);
        return "WARP не подключился.";
    }

    private static async Task PrepareConfig(string runtimeConfig, CancellationToken cancellation)
    {
        var hasLocalConfig = File.Exists(Config);
        var previousLocal = !hasLocalConfig && File.Exists(PreviousLocalConfig);
        var migrateProtected = !hasLocalConfig && !previousLocal && File.Exists(LegacyProtectedConfig);
        var migrateJson = !hasLocalConfig && !previousLocal && !migrateProtected && File.Exists(LegacyConfig);
        var register = !hasLocalConfig && !previousLocal && !migrateProtected && !migrateJson;
        byte[] data;
        if (hasLocalConfig || previousLocal || migrateProtected)
        {
            var source = hasLocalConfig ? Config : previousLocal ? PreviousLocalConfig : LegacyProtectedConfig;
            data = ProtectedData.Unprotect(File.ReadAllBytes(source), null, DataProtectionScope.CurrentUser);
        }
        else if (migrateJson)
            data = File.ReadAllBytes(LegacyConfig);
        else
        {
            await Run(Executable, "-c \"" + runtimeConfig + "\" register --accept-tos --name OmnissiahBreakwall", 35000, false, cancellation);
            data = File.ReadAllBytes(runtimeConfig);
        }

        try
        {
            cancellation.ThrowIfCancellationRequested();
            ReadConfig(data);
            if (!hasLocalConfig) SaveProtectedConfig(data);
            if (migrateProtected) File.Delete(LegacyProtectedConfig);
            if (migrateJson) File.Delete(LegacyConfig);
            if (!register) File.WriteAllBytes(runtimeConfig, data);
        }
        finally { Array.Clear(data, 0, data.Length); }
    }

    private static void SaveProtectedConfig(byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Config));
        var temporary = Config + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser));
            File.Move(temporary, Config);
        }
        finally { File.Delete(temporary); }
    }

    private static Dictionary<string, string> ReadConfig(byte[] data)
    {
        var config = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(
            Encoding.UTF8.GetString(data).TrimStart('\uFEFF'));
        string key, peer;
        if (config == null || !config.TryGetValue("private_key", out key) || string.IsNullOrWhiteSpace(key) ||
            !config.TryGetValue("endpoint_pub_key", out peer) || string.IsNullOrWhiteSpace(peer))
            throw new InvalidDataException("Конфигурация WARP повреждена.");
        return config;
    }

    private static IPAddress Address(Dictionary<string, string> config, string field, AddressFamily family)
    {
        string value;
        IPAddress address;
        if (!config.TryGetValue(field, out value) || !IPAddress.TryParse(value, out address) || address.AddressFamily != family)
            throw new InvalidDataException("Некорректный адрес в конфигурации WARP: " + field);
        return address;
    }

    private void StartTunnel(string runtimeConfig, bool useHttp2)
    {
        connected = false;
        var child = new Process { StartInfo = Info(Executable, "-c \"" + runtimeConfig +
            "\" nativetun --interface-name " + adapterName + " --always-reconnect" +
            (useHttp2 ? " --http2" : "")) };
        child.ErrorDataReceived += (sender, args) =>
        {
            if (args.Data == null) return;
            if (args.Data.EndsWith("Connected to MASQUE server", StringComparison.Ordinal)) connected = true;
            if (args.Data.Contains("Tunnel connection lost:")) connected = false;
        };
        try
        {
            job = Engine.CreateKillJob();
            child.Start();
            tunnel = child;
            checkAdapter = true;
            if (!Engine.AssignProcessToJobObject(job, child.Handle))
                throw new System.ComponentModel.Win32Exception();
            child.BeginErrorReadLine();
            child.BeginOutputReadLine();
        }
        catch
        {
            if (tunnel == null) child.Dispose();
            StopTunnel();
            throw;
        }
    }

    // The sibling prefixes along the endpoint's /32 path cover every other IPv4 address.
    // Its existing route therefore continues to carry the outer MASQUE connection.
    internal static IEnumerable<string> TunnelPrefixes(IPAddress endpoint)
    {
        var bytes = endpoint.GetAddressBytes();
        for (var bit = 0; bit < 32; bit++)
        {
            var network = new byte[4];
            var octet = bit / 8;
            var mask = 128 >> (bit % 8);
            Array.Copy(bytes, network, octet);
            network[octet] = (byte)((bytes[octet] ^ mask) & (256 - mask));
            yield return new IPAddress(network) + "/" + (bit + 1);
        }
    }

    private async Task AddRoutes(IPAddress endpoint, CancellationToken cancellation)
    {
        var adapter = NetworkInterface.GetAllNetworkInterfaces().Single(nic => nic.Name == adapterName);
        var properties = adapter.GetIPProperties();
        ipv4Index = properties.GetIPv4Properties().Index;
        ipv6Index = properties.GetIPv6Properties().Index;
        foreach (var prefix in TunnelPrefixes(endpoint).Concat(new[] { "2000::/3" }))
        {
            cancellation.ThrowIfCancellationRequested();
            if (!Running) throw new InvalidOperationException("Соединение WARP прервалось.");
            // Let a route command finish so every installed route can be removed if startup is canceled.
            await Route("add", prefix);
            routes.Add(prefix);
        }
        cancellation.ThrowIfCancellationRequested();
    }

    public Task Disconnect() { return Disconnect(true); }

    private async Task Disconnect(bool removeConfig)
    {
        Exception failure = null;
        try { await official.Disconnect(); }
        catch (Exception error) { failure = error; }
        // An official-client failure must not skip cleanup of our own tunnel.
        try
        {
            for (var index = routes.Count - 1; index >= 0; index--)
            {
                if (!NetworkInterface.GetAllNetworkInterfaces().Any(nic => nic.Name == adapterName)) break;
                try
                {
                    await Route("delete", routes[index]);
                    routes.RemoveAt(index);
                }
                catch (Exception error) { failure = error; }
            }
        }
        catch (Exception error) { if (failure == null) failure = error; }
        finally
        {
            try { StopTunnel(); }
            catch (Exception error) { if (failure == null) failure = error; }
        }
        if (removeConfig)
        {
            try { RemoveSessionConfig(); }
            catch (Exception error) { if (failure == null) failure = error; }
        }
        // Routes belong to the temporary adapter. If it is gone, Windows
        // removes those routes even if netsh could not delete one explicitly.
        if (routes.Count != 0 && !NetworkInterface.GetAllNetworkInterfaces().Any(nic => nic.Name == adapterName))
            routes.Clear();
        if (checkAdapter && tunnel == null)
        {
            var wait = Stopwatch.StartNew();
            while (AdapterIsUp() && wait.ElapsedMilliseconds < 2500) await Task.Delay(100);
            checkAdapter = AdapterIsUp();
            if (!checkAdapter && !NetworkInterface.GetAllNetworkInterfaces().Any(nic => nic.Name == adapterName))
                routes.Clear();
        }
        if (official.OwnsConnection || tunnel != null || job != null || routes.Count != 0 || checkAdapter ||
            (removeConfig && sessionConfig != null) || failure is ProcessCleanupException)
            throw new InvalidOperationException("Не удалось полностью отключить проверочное подключение WARP.", failure);
    }

    private bool AdapterIsUp()
    {
        return NetworkInterface.GetAllNetworkInterfaces().Any(nic =>
            nic.Name == adapterName && nic.OperationalStatus == OperationalStatus.Up);
    }

    private Task Route(string verb, string prefix)
    {
        var ipv6 = prefix.Contains(":");
        return Run(Path.Combine(Environment.SystemDirectory, "netsh.exe"),
            "interface " + (ipv6 ? "ipv6" : "ipv4") + " " + verb + " route prefix=" + prefix +
            " interface=" + (ipv6 ? ipv6Index : ipv4Index) + " nexthop=" + (ipv6 ? "::" : "0.0.0.0") +
            " store=active" + (verb == "add" ? " metric=1" : ""), 4000, true);
    }

    private static ProcessStartInfo Info(string path, string arguments)
    {
        return new ProcessStartInfo(path, arguments) {
            WorkingDirectory = RuntimeDirectory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
    }

    private static async Task Run(string path, string arguments, int timeout, bool includeOutput,
        CancellationToken cancellation = default(CancellationToken))
    {
        cancellation.ThrowIfCancellationRequested();
        using (var commandJob = Engine.CreateKillJob())
        using (var command = Process.Start(Info(path, arguments)))
        {
            try
            {
                if (!Engine.AssignProcessToJobObject(commandJob, command.Handle))
                    throw new System.ComponentModel.Win32Exception();
                var output = command.StandardOutput.ReadToEndAsync();
                var errors = command.StandardError.ReadToEndAsync();
                await WaitForCommand(command, timeout, cancellation, "Компонент WARP не ответил вовремя.");
                Engine.StopOwnedCommand(commandJob, command);
                var result = (await output) + (await errors);
                cancellation.ThrowIfCancellationRequested();
                if (command.ExitCode != 0)
                    throw new InvalidOperationException(includeOutput ? result.Trim() :
                        "Не удалось зарегистрировать устройство WARP. Код " + command.ExitCode + ".");
            }
            finally { if (!commandJob.IsClosed) Engine.StopOwnedCommand(commandJob, command); }
        }
    }

    internal static async Task WaitForCommand(Process process, int timeout, CancellationToken cancellation, string timeoutMessage)
    {
        try
        {
            if (await Task.Run(() => Engine.WaitForExit(process, timeout, cancellation))) return;
        }
        catch (OperationCanceledException) { }
        await Task.Run(() =>
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { if (!process.HasExited) throw; }
            if (!process.WaitForExit(2000))
                throw new InvalidOperationException("Не удалось остановить команду WARP.");
        });
        cancellation.ThrowIfCancellationRequested();
        throw new TimeoutException(timeoutMessage);
    }

    private void StopTunnel()
    {
        try { if (job != null) { Engine.StopOwnedJob(job); job = null; } }
        finally
        {
            if (tunnel != null)
            {
                Engine.StopOwnedProcess(tunnel);
                tunnel.Dispose();
                tunnel = null;
                connected = false;
            }
        }
    }

    public void Dispose()
    {
        try { StopTunnel(); }
        finally { RemoveSessionConfig(); }
    }
}

internal sealed class OfficialWarp
{
    private readonly string executable;
    private readonly Func<string, CancellationToken, Task<string>> command;
    private readonly int disconnectTimeout = 10000;

    public OfficialWarp()
    {
        executable = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(folder => Path.Combine(Environment.GetFolderPath(folder), @"Cloudflare\Cloudflare WARP\warp-cli.exe"))
            .FirstOrDefault(File.Exists);
        command = Run;
    }

    internal OfficialWarp(Func<string, CancellationToken, Task<string>> command) { this.command = command; }
    internal OfficialWarp(Func<string, CancellationToken, Task<string>> command, int disconnectTimeout)
    { this.command = command; this.disconnectTimeout = disconnectTimeout; }

    public bool Installed { get { return executable != null && File.Exists(executable); } }
    public bool OwnsConnection { get; private set; }

    public async Task<string> Connect(Func<bool> otherVpnActive, CancellationToken cancellation)
    {
        var status = await Status(cancellation);
        if (status != "Connected" && otherVpnActive()) return "WARP пропущен: обнаружен другой активный VPN.";
        if (status != "Disconnected" && status != "Connected")
            return "Cloudflare WARP занят. Дождитесь завершения подключения.";

        var settings = await command("settings list", cancellation);
        if (!Regex.IsMatch(settings, @"(?im)\bMode:\s*(Warp|WarpWithDnsOverHttps)\s*$"))
            return "В клиенте Cloudflare выберите режим WARP.";
        if (status == "Connected") return Warp.ConnectedMessage;
        if (otherVpnActive()) return "WARP пропущен: обнаружен другой активный VPN.";

        status = await Status(cancellation);
        if (status == "Connected") return Warp.ConnectedMessage;
        if (status != "Disconnected") return "Cloudflare WARP уже подключается.";

        cancellation.ThrowIfCancellationRequested();
        // The service may begin connecting before warp-cli returns.
        OwnsConnection = true;
        Exception failure = null;
        try
        {
            await command("connect", cancellation);
            var wait = Stopwatch.StartNew();
            while (wait.Elapsed < TimeSpan.FromSeconds(18))
            {
                if (otherVpnActive()) break;
                if (await Status(cancellation) == "Connected") return Warp.ConnectedMessage;
                await Task.Delay(500, cancellation);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) { failure = error; }
        await Disconnect();
        if (failure != null) throw new InvalidOperationException(failure.Message, failure);
        return otherVpnActive() ? "WARP пропущен: обнаружен другой активный VPN." :
            "Cloudflare WARP не подключился вовремя.";
    }

    public async Task Disconnect()
    {
        if (!OwnsConnection) return;
        Exception failure = null;
        try { await command("disconnect", CancellationToken.None); }
        catch (Exception error) { failure = error; }
        var wait = Stopwatch.StartNew();
        do
        {
            try
            {
                if (await Status(CancellationToken.None) == "Disconnected")
                {
                    OwnsConnection = false;
                    return;
                }
            }
            catch (Exception error) { failure = error; }
            await Task.Delay(100);
        } while (wait.ElapsedMilliseconds < disconnectTimeout);
        // Keep ownership on timeout/error: UI must allow another stop attempt,
        // and final run cleanup must not silently leave the service connected.
        throw new InvalidOperationException("Cloudflare WARP не подтвердил отключение. Повторите остановку подключения.", failure);
    }

    private async Task<string> Status(CancellationToken cancellation)
    {
        var output = await command("--json status", cancellation);
        cancellation.ThrowIfCancellationRequested();
        var json = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(output);
        object status;
        if (json == null || !json.TryGetValue("status", out status) || !(status is string))
            throw new InvalidOperationException("Не удалось прочитать статус Cloudflare WARP.");
        return (string)status;
    }

    private async Task<string> Run(string arguments, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(executable, "--no-ansi --no-paginate " + arguments) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        using (var commandJob = Engine.CreateKillJob())
        using (var process = Process.Start(info))
        {
            try
            {
                if (!Engine.AssignProcessToJobObject(commandJob, process.Handle))
                    throw new System.ComponentModel.Win32Exception();
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                await Warp.WaitForCommand(process, 5000, cancellation, "Официальный клиент Cloudflare WARP не ответил.");
                Engine.StopOwnedCommand(commandJob, process);
                var output = (await stdout).Trim();
                var error = (await stderr).Trim();
                cancellation.ThrowIfCancellationRequested();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("Cloudflare WARP: " + (error.Length > 0 ? error : output));
                return output;
            }
            finally { if (!commandJob.IsClosed) Engine.StopOwnedCommand(commandJob, process); }
        }
    }
}
