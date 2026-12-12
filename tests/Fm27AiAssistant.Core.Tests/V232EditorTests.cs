using System.Text.Json;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V232EditorTests
{
    [Theory]
    [InlineData("0到200之间。", 0, 200)]
    [InlineData("-10到200之间。", -10, 200)]
    [InlineData("1 to 10,000.", 1, 10000)]
    [InlineData("167", null, null)]
    [InlineData("€45万", null, null)]
    public void Numeric_limits_come_from_hints_not_current_values(string hint, int? min, int? max)
    {
        Assert.Equal((min, max), IgeFieldRules.Limits(hint, false, false));
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("10000", true)]
    [InlineData("10001", false)]
    [InlineData("0", false)]
    [InlineData("一万", false)]
    public void Staff_reputation_is_limited_by_the_native_group(string value, bool valid)
    {
        var limits = IgeFieldRules.Limits("7281", true, false);
        var field = new IgeFieldEntry { Kind = "number", Label = "当前声望", Minimum = limits.Min, Maximum = limits.Max };
        Assert.Equal(valid, IgeFieldRules.Accepts(field, "set_field", value));
        Assert.Equal(((int?)1, (int?)20), IgeFieldRules.Limits("10", false, true));
    }

    [Fact]
    public void Shared_labels_are_matched_by_input_kind_and_duplicate_choices_rejected()
    {
        Assert.True(IgeFieldRules.Matches("set_field", "number"));
        Assert.False(IgeFieldRules.Matches("set_field", "checkbox"));
        Assert.False(IgeFieldRules.Matches("toggle", "number"));
        Assert.True(IgeFieldRules.Matches("toggle", "checkbox"));
        var dd = new IgeFieldEntry { Kind = "dropdown", Choices = ["完美", "", "较好", "较好"] };
        Assert.True(IgeFieldRules.Accepts(dd, "select_option", "完美"));
        Assert.False(IgeFieldRules.Accepts(dd, "select_option", "较好"));
        Assert.False(IgeFieldRules.Accepts(dd, "select_option", ""));
        Assert.False(IgeFieldRules.Accepts(dd, "set_field", "1"));
    }

    [Fact]
    public void Staff_member_is_never_queried_as_a_player()
    {
        var (target, args) = McpToolConsolidation.Resolve("get_ige",
            JsonSerializer.SerializeToElement(new { mode = "hidden_profile", target_type = "staff", query = "教练", open_panel = false }));
        Assert.Equal("get_ige_panel_state", target);
        Assert.Equal("教练", args.GetProperty("target_name").GetString());
        Assert.Equal("隐藏属性", args.GetProperty("tab").GetString());
        Assert.False(args.GetProperty("open_panel").GetBoolean());
        Assert.False(args.TryGetProperty("query", out _));
    }

    [Theory]
    [InlineData("move_player_to_club", "club_name")]
    [InlineData("set_ca_pa", "pa")]
    [InlineData("toggle_unsackable", "enabled")]
    [InlineData("set_finances", "bank_balance")]
    [InlineData("set_facilities", "training_facilities")]
    public void Quick_edits_require_values(string action, string missing)
    {
        var args = JsonSerializer.SerializeToElement(new { mode = "quick_action", player_id = 12, action });
        var ex = Assert.Throws<ArgumentException>(() => McpArgumentRules.Check("propose_ige", args));
        Assert.Contains(missing, ex.Message);
    }
}
