using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

internal sealed class CustomGame
{
    internal readonly string Name;
    internal readonly string Executable;
    internal readonly string Tcp;
    internal readonly string Udp;
    internal readonly bool Enabled;

    internal CustomGame(string name, string executable, string tcp, string udp, bool enabled)
    {
        Name = name.Trim();
        if (Name.Length == 0 || Name.Length > 80 || Name.Contains("|") || Name.Any(char.IsControl))
            throw new ArgumentException("Укажите название игры до 80 символов без знака |.");

        Executable = Path.GetFileName(executable.Trim());
        if (Executable.Length <= 4 || Executable.Length > 255 ||
            !Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            Executable.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            Executable.IndexOfAny(new[] { ',', '@', ':', '|' }) >= 0 || Executable.Any(char.IsControl))
            throw new ArgumentException("Укажите имя исполняемого файла с расширением .exe без запятых и знака @.");

        Tcp = Ports(tcp, "TCP");
        Udp = Ports(udp, "UDP");
        if (Tcp.Length == 0 && Udp.Length == 0)
            throw new ArgumentException("Укажите хотя бы один порт TCP или UDP.");
        Enabled = enabled;
    }

    private static string Ports(string input, string protocol)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        var ranges = new List<KeyValuePair<int, int>>();
        foreach (var part in input.Split(',', ';'))
        {
            var match = Regex.Match(part, @"\A\s*([0-9]{1,5})(?:\s*-\s*([0-9]{1,5}))?\s*\z");
            if (!match.Success)
                throw new ArgumentException(protocol + " – используйте номера и диапазоны через запятую, например 443, 27015-27020.");
            int first = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            int last = match.Groups[2].Success ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : first;
            if (first < 1 || last > 65535 || first > last)
                throw new ArgumentException(protocol + " – допустимы порты от 1 до 65535. Начало диапазона не должно превышать конец.");
            ranges.Add(new KeyValuePair<int, int>(first, last));
        }

        var merged = new List<KeyValuePair<int, int>>();
        foreach (var range in ranges.OrderBy(r => r.Key))
        {
            int index = merged.Count - 1;
            if (index < 0 || range.Key > merged[index].Value + 1)
                merged.Add(range);
            else
                merged[index] = new KeyValuePair<int, int>(merged[index].Key, Math.Max(merged[index].Value, range.Value));
        }
        return string.Join(",", merged.Select(r => r.Key == r.Value ? r.Key.ToString(CultureInfo.InvariantCulture) :
            string.Format(CultureInfo.InvariantCulture, "{0}-{1}", r.Key, r.Value)));
    }

    internal string Serialize()
    {
        return "Game=" + string.Join("|", Name, Executable, Tcp, Udp, Enabled.ToString());
    }

    internal static CustomGame Parse(string value)
    {
        var fields = value.Split('|');
        bool enabled;
        if (fields.Length != 5 || !bool.TryParse(fields[4], out enabled))
            throw new ArgumentException("Повреждена запись игры в strategies.txt.");
        return new CustomGame(fields[0], fields[1], fields[2], fields[3], enabled);
    }
}
