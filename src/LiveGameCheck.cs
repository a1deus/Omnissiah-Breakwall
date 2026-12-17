using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal interface ILiveGameCheck
{
    void Begin(AutoCandidate candidate);
    Task<ProbeReport> Test(AutoCandidate candidate, Func<Task> verify, Action<string> report, CancellationToken cancellation);
}

internal sealed class LiveGameCheck : ILiveGameCheck
{
    private readonly Func<AutoGroup, CancellationToken, Task<ProbeReport>> web;
    private readonly string darktideLogs = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Fatshark", "Darktide", "console_logs");
    public LiveGameCheck(Func<AutoGroup, CancellationToken, Task<ProbeReport>> web) { this.web = web; }

    public void Begin(AutoCandidate candidate)
    {
        if (candidate.Group == AutoGroup.SpaceMarine2)
            candidate.SpaceMarineTraffic = new SpaceMarineEchoObservation();
    }

    public Task<ProbeReport> Test(AutoCandidate candidate, Func<Task> verify, Action<string> report,
        CancellationToken cancellation)
    {
        return candidate.Group == AutoGroup.Darktide ? ObserveDarktide(candidate, verify, report, cancellation) :
            ObserveSpaceMarine(candidate, verify, report, cancellation);
    }


    private async Task<ProbeReport> ObserveSpaceMarine(AutoCandidate candidate, Func<Task> verify, Action<string> report,
        CancellationToken cancellation)
    {
        int pid;
        using (var game = SingleGame(SpaceMarineUdpOwnership.GameProcessName))
            pid = game == null ? 0 : game.Id;
        report("Проверяем TLS. Начните подключение в игре.");
        var tls = await web(candidate.Group, cancellation);
        if (candidate.Skip) return Skipped();
        if (!tls.Passed)
        {
            report("TLS не ответил. Повторяем проверку с тем же профилем.");
            await Task.Delay(1000, cancellation);
            await verify();
            tls = await web(candidate.Group, cancellation);
            if (!tls.Passed) return tls;
        }
        report("TLS доступен. Ждём новый UDP-запрос игры и ответ.");
        var wait = Stopwatch.StartNew();
        var traffic = candidate.SpaceMarineTraffic;
        TimeSpan? requestAt = null;
        TimeSpan? outsideAt = null;
        while (wait.Elapsed < TimeSpan.FromMinutes(3) || candidate.CanConfirm)
        {
            cancellation.ThrowIfCancellationRequested();
            await verify();
            if (candidate.Skip) return Skipped();
            using (var process = SingleGame(SpaceMarineUdpOwnership.GameProcessName))
            {
                if (pid != 0 && (process == null || process.Id != pid)) return Closed();
                if (process != null) pid = process.Id;
            }
            if (traffic.ReplySeen && pid != 0 && traffic.ReplyPid == pid)
            {
                if (!candidate.CanConfirm)
                {
                    candidate.CanConfirm = true;
                    wait.Restart();
                    report("TLS и UDP проверены. Войдите в сетевой матч и нажмите «Я в матче».");
                }
                if (candidate.Confirmed)
                    return new ProbeReport { Passed = true, Detail = "TLS и UDP проверены. Матч подтверждён игроком." };
                if (wait.Elapsed >= TimeSpan.FromMinutes(10))
                    return Incomplete("TLS и UDP доступны. Игрок не подтвердил вход в матч.");
            }
            else if (traffic.RequestSeen)
            {
                if (!requestAt.HasValue) requestAt = wait.Elapsed;
                if (wait.Elapsed - requestAt.Value >= TimeSpan.FromSeconds(30))
                    return new ProbeReport { Detail = "Нет ответа на запрос игры за 30 с." };
            }
            else if (traffic.RequestOutsideScope)
            {
                if (!outsideAt.HasValue) outsideAt = wait.Elapsed;
                if (wait.Elapsed - outsideAt.Value >= TimeSpan.FromSeconds(2))
                    return new ProbeReport { RefreshScope = true, EndGroup = true,
                        Detail = "Адрес диагностики снова изменился. Повторите вход и подбор." };
            }
            await Task.Delay(400, cancellation);
        }
        return Incomplete("TLS доступен. Нет свежего обмена UDP. Повторите вход в игру.");
    }

    private static Process SingleGame(string name)
    {
        var games = Process.GetProcessesByName(name);
        if (games.Length == 1) return games[0];
        foreach (var game in games) game.Dispose();
        if (games.Length > 1) throw new InvalidOperationException("Оставьте запущенной одну копию игры.");
        return null;
    }

    private static ProbeReport Closed() { return Incomplete("Игра закрылась или перезапустилась. Запустите подбор заново."); }
    private static ProbeReport Skipped() { return new ProbeReport { Detail = "Пропущено игроком." }; }
    private static ProbeReport Incomplete(string detail) { return new ProbeReport { EndGroup = true, Detail = detail }; }

    private FileInfo CurrentDarktideLog(DateTime started)
    {
        if (!Directory.Exists(darktideLogs)) return null;
        return new DirectoryInfo(darktideLogs).EnumerateFiles("console-*.log")
            .Where(file => file.CreationTimeUtc >= started.AddSeconds(-15))
            .OrderByDescending(file => file.CreationTimeUtc).FirstOrDefault();
    }

    private async Task<ProbeReport> ObserveDarktide(AutoCandidate candidate, Func<Task> verify, Action<string> report, CancellationToken cancellation)
    {
        // Both the offset and UTC event time matter: the game may flush old lines late.
        var armed = DateTime.UtcNow;
        var state = new DarktideLiveState();
        var wait = Stopwatch.StartNew();
        var deadline = TimeSpan.FromMinutes(3);
        var revision = state.Revision;
        var lastMessage = "Запустите Darktide и начните вход с титульного экрана.";
        var nextHint = TimeSpan.Zero;
        var pid = 0;
        DarktideLogTail tail = null;
        try
        {
            while (wait.Elapsed < deadline && wait.Elapsed < TimeSpan.FromMinutes(25))
            {
                cancellation.ThrowIfCancellationRequested();
                await verify();
                if (candidate.Skip) return Skipped();
                using (var game = SingleGame("Darktide"))
                {
                    if (pid != 0 && (game == null || game.Id != pid)) return Closed();
                    if (game != null)
                    {
                        pid = game.Id;
                        if (tail == null)
                        {
                            var file = CurrentDarktideLog(game.StartTime.ToUniversalTime());
                            if (file != null)
                            {
                                tail = new DarktideLogTail(file.FullName, file.CreationTimeUtc < armed ? -1 : 0, armed);
                                lastMessage = candidate.PreviousFailure + "Начните вход с титульного экрана.";
                                nextHint = TimeSpan.Zero;
                            }
                        }
                        if (tail != null) tail.Read(state);
                        if (state.Stage == DarktideStage.SigningIn && state.Error == null)
                            state.ObserveMenu(DarktideMenu.Visible(game));
                        else if (state.WatchMatchHud)
                            state.ObserveMatchHud(DarktideMenu.Visible(game, true));
                    }
                }
                if (state.Error != null) return new ProbeReport { Detail = state.Error };
                if (state.MatchEntered)
                {
                    candidate.CompletedStages = 3;
                    report("Матч загружен. Завершаем проверку.");
                    return new ProbeReport { Passed = true, Detail = "Подтверждены меню, Моунингстар и сетевой матч." };
                }
                if (state.Revision != revision)
                {
                    revision = state.Revision;
                    deadline = wait.Elapsed + state.Timeout;
                    lastMessage = state.Message;
                    nextHint = TimeSpan.Zero;
                }
                if (wait.Elapsed >= nextHint)
                {
                    nextHint = wait.Elapsed + TimeSpan.FromSeconds(1);
                    var remaining = (deadline < TimeSpan.FromMinutes(25) ? deadline : TimeSpan.FromMinutes(25)) - wait.Elapsed;
                    candidate.CompletedStages = state.HubEntered ? 2 : state.Stage == DarktideStage.Menu ? 1 : 0;
                    report(lastMessage + " · " + remaining.ToString(@"mm\:ss"));
                }
                await Task.Delay(400, cancellation);
            }
            return Incomplete(state.TimeoutMessage);
        }
        finally { if (tail != null) tail.Dispose(); }
    }
}

internal sealed class DarktideLogTail : IDisposable
{
    private readonly FileStream log;
    private readonly byte[] buffer = new byte[8192];
    private readonly StringBuilder line = new StringBuilder();
    private bool discardLine;
    public string Path { get; private set; }

    private readonly DateTime? armed;
    public DarktideLogTail(string path, long offset, DateTime? armed = null)
    {
        this.armed = armed;
        Path = path;
        log = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        // Directory metadata can lag writes to an open log on Windows.
        if (offset == -1) offset = log.Length;
        if (offset == 0) return;
        if (offset > log.Length)
        {
            log.Dispose();
            throw new IOException("Журнал Darktide был заменён.");
        }
        log.Position = offset - 1;
        discardLine = log.ReadByte() != '\n';
    }

    public void Read(DarktideLiveState state)
    {
        if (log.Position > log.Length) throw new IOException("Журнал Darktide был заменён.");
        // Read a bounded chunk on the launcher thread, retaining partial lines.
        for (var block = 0; block < 16; block++)
        {
            var count = log.Read(buffer, 0, buffer.Length);
            for (var index = 0; index < count; index++)
            {
                var value = (char)buffer[index];
                if (value == '\n')
                {
                    if (!discardLine)
                    {
                        var text = line.ToString();
                        if (!armed.HasValue || Fresh(text, armed.Value, DateTime.UtcNow)) state.Accept(text);
                    }
                    line.Clear();
                    discardLine = false;
                }
                else if (line.Length >= 4096) discardLine = true;
                else if (!discardLine) line.Append(value);
            }
            if (count < buffer.Length || state.Error != null || state.MatchEntered) return;
        }
    }

    internal static bool Fresh(string text, DateTime from, DateTime now)
    {
        TimeSpan stamp;
        if (text.Length < 13 || !TimeSpan.TryParseExact(text.Substring(0, 12), @"hh\:mm\:ss\.fff",
            System.Globalization.CultureInfo.InvariantCulture, out stamp)) return false;
        var time = now.Date + stamp;
        if (time > now.AddHours(12)) time = time.AddDays(-1);
        return time >= from && time <= now.AddSeconds(2);
    }

    public void Dispose() { log.Dispose(); }
}

internal enum DarktideStage { Waiting, SigningIn, Menu, Hub }

internal sealed class DarktideLiveState
{
    private enum Step { None, HubLoadingStarted, HubSearch, HubLobby, HubLoading, MissionSearch, MissionLobby, MissionLoading, MissionInit, MissionSpawn }
    private Step step;
    private int menuFrames, hudFrames;
    private bool JoinedMission
    {
        get { return step == Step.MissionLobby || step == Step.MissionLoading ||
            step == Step.MissionInit || step == Step.MissionSpawn; }
    }
    internal bool WatchMatchHud
    {
        get { return HubEntered && !MatchEntered && Error == null && JoinedMission && step != Step.MissionLobby; }
    }
    internal void ObserveMatchHud(bool squadVisible)
    {
        if (!WatchMatchHud || !squadVisible) { hudFrames = 0; return; }
        if (++hudFrames >= 3) MatchEntered = true;
    }
    private bool loadingPackages, visualMenu;
    public int Revision { get; private set; }
    public string Message { get; private set; }
    public DarktideStage Stage { get; private set; }
    public bool HubEntered { get { return Stage == DarktideStage.Hub; } }
    public bool MatchEntered { get; private set; }
    public string Error { get; private set; }
    public TimeSpan Timeout
    {
        get { return TimeSpan.FromMinutes(HubEntered ? 10 : Stage == DarktideStage.Menu ? 5 :
            Stage == DarktideStage.SigningIn ? (loadingPackages ? 5 : 2) : 3); }
    }
    public string TimeoutMessage
    {
        get
        {
            if (HubEntered) return "Хаб загружен. Вход в матч не подтверждён.";
            if (Stage == DarktideStage.Menu) return "Подтверждено только меню. Хаб и матч не проверены.";
            if (Stage == DarktideStage.SigningIn) return "Не удалось подтвердить меню. Оставьте выбор персонажа видимым при повторном входе.";
            return "Нужен новый вход с титульного экрана. Повторите подбор.";
        }
    }

    private void Notify(string message)
    {
        Revision++;
        Message = message;
    }

    public DarktideLiveState() { Revision = 1; }

    // A late log flush must not keep the user on 0/3. This hint never
    // supplies an authorization event, lobby, gameplay transition or pass.
    internal void ObserveMenu(bool visible)
    {
        if (Stage != DarktideStage.SigningIn || Error != null || !visible)
        {
            menuFrames = 0;
            return;
        }
        if (++menuFrames >= 2) EnterMenu(true);
    }

    private void EnterMenu(bool visual)
    {
        Stage = DarktideStage.Menu;
        visualMenu = visual;
        Notify("Меню. Выберите персонажа и войдите в Моунингстар.");
    }

    // Stop this profile on the first terminal game failure. Individual
    // backend/gzip retries are not terminal state transitions.
    private void Failed(string stage)
    {
        step = Step.None;
        visualMenu = false;
        Error = "Ошибка подключения: " + stage + ".";
    }

    public void Accept(string line)
    {
        if (Error != null || MatchEntered) return;
        if (Contains(line, "[Lua] INFO [StateTitle] Changing state account_signin -> signing_in"))
        {
            step = Step.None;
            Stage = DarktideStage.SigningIn;
            menuFrames = hudFrames = 0;
            loadingPackages = visualMenu = false;
            Notify("Вход в сеть. Ждём выбор персонажа.");
        }
        else if (Stage == DarktideStage.SigningIn && !loadingPackages &&
            Contains(line, "[Lua] INFO [StateTitle] Changing state signing_in -> loading_packages"))
        {
            loadingPackages = true;
            Notify("Игра загружает данные. Если выбор персонажа уже открыт, нажмите «Начать».");
        }
        else if ((Stage == DarktideStage.SigningIn || visualMenu) &&
            (Contains(line, "[Lua] INFO [ConstantElementLoading] State changed StateTitle -> StateMainMenu") ||
             Contains(line, "[Lua] INFO [StateMainMenu] Starting the game with selected character ")))
        {
            if (Stage == DarktideStage.SigningIn) EnterMenu(false);
            visualMenu = false;
        }
        else if ((Stage == DarktideStage.SigningIn || visualMenu) &&
            Contains(line, "[Lua] INFO [StateTitle] Changing state ") &&
            line.TrimEnd().EndsWith(" -> error", StringComparison.Ordinal))
        {
            Stage = DarktideStage.Waiting;
            Failed("вход в сеть");
        }
        else if (Contains(line, "[Lua] INFO [ConstantElementLoading] State changed StateMainMenu -> StateLoading"))
        {
            if (Stage == DarktideStage.SigningIn || visualMenu) EnterMenu(false);
            if (Stage == DarktideStage.Menu) step = Step.HubLoadingStarted;
        }
        else if (Contains(line, "[Lua] INFO [PartyImmateriumHubSessionBoot] Searching for WAN lobby on "))
        {
            if (!visualMenu && (Stage == DarktideStage.Menu || HubEntered))
            {
                Stage = DarktideStage.Menu;
                step = Step.HubSearch;
                Notify("Меню. Ищем лобби Моунингстара.");
            }
            else if (Stage == DarktideStage.Waiting)
                Notify("Вход начался до проверки. Вернитесь на титульный экран и войдите заново.");
        }
        else if (step == Step.HubSearch && Contains(line, "[Lua] INFO [PartyImmateriumHubSessionBoot] Joined lobby "))
            step = Step.HubLobby;
        else if (step == Step.HubLobby && Contains(line, "[Lua] INFO [MechanismHub] Loading hub level "))
            step = Step.HubLoading;
        else if (Contains(line, "[Lua] INFO [PartyImmateriumMissionSessionBoot] Searching for WAN lobby on "))
        {
            hudFrames = 0;
            step = HubEntered ? Step.MissionSearch : Step.None;
            if (HubEntered) Notify("Моунингстар. Ждём загрузку сетевого матча.");
        }
        else if (step == Step.MissionSearch && Contains(line, "[Lua] INFO [PartyImmateriumMissionSessionBoot] Joined lobby "))
            step = Step.MissionLobby;
        else if (step == Step.MissionLobby &&
            Contains(line, "[Lua] INFO [ConstantElementLoading] State changed GameplayStateRun -> StateLoading"))
            step = Step.MissionLoading;
        else if ((step == Step.MissionLobby || step == Step.MissionLoading) &&
            Contains(line, "[Lua] INFO [ConstantElementLoading] State changed StateLoading -> GameplayStateInit"))
            step = Step.MissionInit;
        else if (step == Step.MissionInit &&
            Contains(line, "[Lua] INFO [LoadTimesReporter] Starting timer wait_for_spawn_timer"))
            step = Step.MissionSpawn;
        // The Run line may be in the next game log buffer. Only accept the
        // expected spawn group after joining and initializing THIS mission.
        else if (step == Step.MissionSpawn && HubEntered &&
            Contains(line, "[Lua] INFO [StateGameplay] [GameplayInitStepStateWaitForGroup][rpc_group_loaded] ") &&
            System.Text.RegularExpressions.Regex.IsMatch(line,
                @" channel_id\(\d+\), spawn_group\((\d+)\), expected_spawn_group\(\1\),"))
            MatchEntered = true;
        else if (Contains(line, "[Lua] INFO [ConstantElementLoading] State changed GameplayStateInit -> GameplayStateRun"))
        {
            if (step == Step.HubLoading)
            {
                Stage = DarktideStage.Hub;
                Notify("Моунингстар. Запустите сетевую миссию.");
            }
            if (JoinedMission && HubEntered) MatchEntered = true;
            step = Step.None;
        }
        else if (Stage == DarktideStage.Menu &&
            Contains(line, "[Lua] INFO [PartyImmateriumHubSessionBoot] hot_join_party_hub_failed"))
            Failed("хаб");
        else if (Contains(line, "[Lua] INFO [MechanismLeftSession] Entered with reason "))
        {
            var reason = line.TrimEnd();
            if (reason.EndsWith(" hot_join_party_hub_failed", StringComparison.Ordinal) ||
                reason.EndsWith(" failed_found_no_lobby", StringComparison.Ordinal) ||
                reason.EndsWith(" pong_timeout", StringComparison.Ordinal) ||
                reason.EndsWith(" transport_error", StringComparison.Ordinal) ||
                reason.EndsWith(" buffer_overflow", StringComparison.Ordinal) ||
                reason.EndsWith(" remote_disconnected", StringComparison.Ordinal))
                FailedLoading();
            else step = Step.None;
        }
        else if (Contains(line, "[Lua] INFO [ConstantElementLoading] State changed ") &&
            line.TrimEnd().EndsWith(" -> StateError", StringComparison.Ordinal))
            FailedLoading();
        else if (step != Step.None &&
            Contains(line, "[Lua] INFO [ConstantElementLoading] State changed StateLoading -> StateExitToMainMenu"))
            FailedLoading();
        else if (Contains(line, "[Lua] INFO [ConstantElementLoading] State changed StateExitToMainMenu -> StateMainMenu"))
        {
            step = Step.None;
            if (HubEntered) { Stage = DarktideStage.Menu; Notify("Вернулись в меню. Заново войдите в хаб и матч."); }
        }
        else if (Contains(line, "[Lua] INFO [ConstantElementLoading] State changed ") &&
            line.TrimEnd().EndsWith(" -> StateTitle", StringComparison.Ordinal))
        {
            step = Step.None;
            Stage = DarktideStage.Waiting;
            visualMenu = false;
            Notify("Начните новый вход с титульного экрана.");
        }
    }

    private void FailedLoading()
    {
        if (Stage == DarktideStage.Waiting) return;
        Failed(step == Step.MissionSearch || JoinedMission ? "матч" :
            Stage == DarktideStage.SigningIn ? "вход в сеть" : "хаб");
    }

    private static bool Contains(string line, string marker)
    {
        return line.Length >= 13 && line.IndexOf(marker, 13, StringComparison.Ordinal) == 13;
    }
}
