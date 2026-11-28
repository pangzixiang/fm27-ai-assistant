using Fm27AiAssistant.Core.Config;

namespace Fm27AiAssistant.Core.Skills;

public sealed record SkillMetadata(string Name, string Description);

internal sealed record Skill(string Name, string DescriptionZh, string DescriptionEn, string BodyZh, string BodyEn)
{
    public SkillMetadata Metadata(bool english) => new(Name, english ? DescriptionEn : DescriptionZh);
    public string Body(bool english) => english ? BodyEn : BodyZh;
}

public sealed class SkillCatalog
{
    private const int MaxFileBytes = 64 * 1024;

    public SkillCatalog(string? directory = null) =>
        DirectoryPath = directory ?? Path.Combine(ConfigStore.DefaultDataDirectory(), "skills");

    public string DirectoryPath { get; }

    public IReadOnlyList<SkillMetadata> List(bool english) =>
        ReadSkills().Values.Select(skill => skill.Metadata(english)).ToArray();

    public string? Load(string name, bool english) =>
        ReadSkills().GetValueOrDefault(name)?.Body(english);

    private Dictionary<string, Skill> ReadSkills()
    {
        var skills = BuiltInSkills.All.ToDictionary(skill => skill.Name, StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var file in Directory.EnumerateFiles(DirectoryPath, "*.md").OrderBy(path => path, StringComparer.Ordinal))
            {
                try
                {
                    var info = new FileInfo(file);
                    if (info.Length > MaxFileBytes)
                    {
                        continue;
                    }

                    var body = File.ReadAllText(file).Replace("\r\n", "\n").Trim();
                    var name = Path.GetFileNameWithoutExtension(file);
                    var description = string.Empty;
                    var end = body.StartsWith("---\n", StringComparison.Ordinal)
                        ? body.IndexOf("\n---\n", 3, StringComparison.Ordinal) : -1;
                    if (end >= 0)
                    {
                        foreach (var line in body[4..end].Split('\n'))
                        {
                            var field = line.Split(':', 2, StringSplitOptions.TrimEntries);
                            if (field.Length != 2) continue;
                            var value = field[1].Trim('"', '\'');
                            if (field[0] == "name") name = value;
                            if (field[0] == "description") description = value;
                        }
                        body = body[(end + 5)..].Trim();
                    }

                    if (name.Length is > 0 and <= 64 && body.Length > 0)
                    {
                        description = string.IsNullOrWhiteSpace(description) ? name : description;
                        description = description[..Math.Min(80, description.Length)];
                        skills[name] = new Skill(name, description, description, body, body);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Ignore an unreadable extension without hiding the built-in skill.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A missing or unreadable directory leaves the built-in catalog available.
        }
        return skills;
    }
}
