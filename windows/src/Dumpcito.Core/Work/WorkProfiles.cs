using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dumpcito.Core.Work;

public sealed class WorkTeam
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Scan { get; set; } = "";
    public string Prep { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Ask { get; set; } = "";
    public string Recap { get; set; } = "";
    public List<string> Examples { get; set; } = new();
}

public sealed class WorkProfiles
{
    public int Version { get; set; }
    public Dictionary<string, string> Templates { get; set; } = new();
    public List<WorkTeam> Teams { get; set; } = new();

    static readonly Regex Placeholder = new(@"\{\{([A-Za-z]+)\}\}", RegexOptions.Compiled);

    public static string Resource(string name)
    {
        using var s = typeof(WorkProfiles).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException("Missing resource " + name);
        using var r = new StreamReader(s, System.Text.Encoding.UTF8);
        return r.ReadToEnd();
    }

    public static WorkProfiles Parse(string json) => JsonSerializer.Deserialize<WorkProfiles>(json, WorkJson.Options) ?? new WorkProfiles();

    public static WorkProfiles Bundled() => Parse(Resource("work.profiles.json"));

    /// A user override replaces the bundled file when it parses and has version 1.
    public static WorkProfiles Load(string? overridePath)
    {
        if (overridePath != null && File.Exists(overridePath))
        {
            try
            {
                var p = Parse(File.ReadAllText(overridePath));
                if (p.Version == 1 && p.Templates.Count > 0) return p;
            }
            catch { }
        }
        return Bundled();
    }

    public WorkTeam Team(string id) =>
        Teams.FirstOrDefault(t => t.Id == id) ?? Teams.FirstOrDefault(t => t.Id == "general") ?? new WorkTeam { Id = "general", Name = "General" };

    public string Render(string templateName, string teamId, IDictionary<string, string>? vars = null)
    {
        var team = Team(teamId);
        var text = Templates.TryGetValue(templateName, out var t) ? t : "";
        text = text.Replace("{{teamScan}}", team.Scan).Replace("{{teamPrep}}", team.Prep).Replace("{{teamPhone}}", team.Phone).Replace("{{teamAsk}}", team.Ask).Replace("{{teamRecap}}", team.Recap);
        return Placeholder.Replace(text, m =>
        {
            var name = m.Groups[1].Value;
            if (vars != null && vars.TryGetValue(name, out var v)) return v;
            return name == "teamName" ? team.Name : "";
        });
    }

    public static string Iso(DateTimeOffset t) => t.ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);

    public static string TimezoneId()
    {
        var tz = TimeZoneInfo.Local;
        if (tz.HasIanaId) return tz.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(tz.Id, out var iana) && !string.IsNullOrEmpty(iana) ? iana : tz.Id;
    }
}
