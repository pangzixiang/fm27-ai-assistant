using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Memory;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class GlobalPreferencesStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"fm27-preferences-{Guid.NewGuid():N}");

    [Fact]
    public void StructuredEditsPreserveFencedExamplesCommentsAndHardBreaks()
    {
        var store = new GlobalPreferencesStore(Path.Combine(_directory, "AGENTS.md"));
        const string original = """
            # Club
            Custom line with a hard break[break]
            Next line

            ```md
            ## Coaching Preferences
            - **Pressing**: sample only
            ```

            <!--
            ## Coaching Preferences
            - **Pressing**: comment only
            -->

            ## Coaching Preferences
            - **Pressing**: high <!-- my comment -->

            ## Other
            Keep this.
            """;
        store.SaveRawMarkdown(original.Replace("[break]", "  ", StringComparison.Ordinal));
        Assert.Equal("high", Assert.Single(store.ParseStructuredRules()).Value);

        store.UpsertRule("pressing", "low");
        var updated = store.LoadRawMarkdown();
        Assert.Contains("Custom line with a hard break  \n", updated);
        Assert.Contains("- **Pressing**: sample only", updated);
        Assert.Contains("- **Pressing**: comment only", updated);
        Assert.Contains("- **pressing**: low <!-- my comment -->", updated);
        Assert.Contains("## Other\nKeep this.", updated);

        Assert.True(store.RemoveRule("PRESSING"));
        Assert.Empty(store.ParseStructuredRules());
        Assert.Contains("<!-- my comment -->", store.LoadRawMarkdown());
    }

    [Fact]
    public async Task TwoStoreInstancesDoNotLoseConcurrentEdits()
    {
        var path = Path.Combine(_directory, "AGENTS.md");
        var stores = new[] { new GlobalPreferencesStore(path), new GlobalPreferencesStore(path) };
        await Task.WhenAll(Enumerable.Range(0, 12).Select(index => Task.Run(() =>
            stores[index % stores.Length].UpsertRule($"Rule {index}", "Value"))));

        Assert.Equal(12, stores[0].ParseStructuredRules().Count);
        Assert.Empty(Directory.EnumerateFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void PromptExcerptRespectsTheCharacterBudget()
    {
        var store = new GlobalPreferencesStore(Path.Combine(_directory, "AGENTS.md"));
        store.SaveRawMarkdown("🏟️abcde\n<!-- hidden -->\n## Empty");

        Assert.Equal("…", store.BuildPromptExcerpt(1));
        Assert.Equal("…", store.BuildPromptExcerpt(2));
        Assert.Equal("🏟…", store.BuildPromptExcerpt(3));
        Assert.DoesNotContain("hidden", store.BuildPromptExcerpt());
        Assert.DoesNotContain("Empty", store.BuildPromptExcerpt());
    }

    [Theory]
    [InlineData("请查看全局偏好并解释高位逼抢", "global", false)]
    [InlineData("How to save a global preference?", "global", false)]
    [InlineData("不要保存当前档偏好，先给我建议", "save", false)]
    [InlineData("请记住这条全局偏好，所有存档都优先安排恢复。", "global", true)]
    [InlineData("Remember this only for this save", "global", false)]
    [InlineData("Remember this only for this save", "save", true)]
    public void PreferenceWritesRequireCurrentUserIntent(string request, string scope, bool expected) =>
        Assert.Equal(expected, PromptBuilder.HasExplicitMemoryWriteIntent(request, scope, "set_preference"));

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
