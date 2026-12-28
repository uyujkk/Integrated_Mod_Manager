using System.Text;
using IntegratedModManager.Core.Eff;

namespace IntegratedModManager.Core.Tests.Eff;

public sealed class EffModTuningTests : IDisposable
{
    private const string Ini = "[Mod]\r\nformat=3\r\nid=Coat\r\n\r\n[KeySwitch1]\r\nkey=ALT+1\r\ntype=cycle\r\n$coat=1,0\r\nlabel=toggle_1\r\n\r\n[KeySwitch2]\r\nkey=CTRL+J\r\ntype=cycle\r\n$hat = 0,1,2\r\nlabel=toggle_2\r\n\r\n"
        + "[KeySwitch3]\r\nkey=CTRL+K\r\ntype=cycle\r\n$coat=0\r\n$hat=1\r\nlabel=both\r\n\r\n[Parameter_coat]\r\nvariable=$coat\r\ntype=int\r\ndefault=0\r\npersist=true\r\n\r\n[Parameter_hat]\r\nvariable=$hat\r\ndefault=0\r\n";
    private const string Panel = """{"tabs":[{"groups":[{"items":[{"id":"control_0","label":"1","variable":"$coat","default":0.0,"keySection":"KeySwitch1"},{"label":"2","default":0.0,"keySection":"KeySwitch2"}]}]}]}""";
    private readonly string _root = Directory.CreateTempSubdirectory("imm-tuning-").FullName;
    private string Mod => Path.Combine(_root, "Coat");
    private string Backups => Path.Combine(_root, "backups");
    private string IniPath => Path.Combine(Mod, "mod.ini");

    public EffModTuningTests()
    {
        Directory.CreateDirectory(Mod);
        File.WriteAllText(IniPath, Ini);
        File.WriteAllText(Path.Combine(Mod, "studio_panel.json"), Panel);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void ItReadsTheSwitchesThatTurnOneThing()
    {
        IReadOnlyList<EffModSwitch> switches = EffModTuning.Read(Mod);
        Assert.Equal(["KeySwitch1", "KeySwitch2"], switches.Select(item => item.Id));
        Assert.Equal(("toggle_2", "CTRL+J", "$hat", "0"), (switches[1].Name, switches[1].Key, switches[1].Variable, switches[1].Default));
        Assert.Equal(["0", "1", "2"], switches[1].Values);
    }

    [Fact]
    public void OnlyTheNamedLinesChangeAndEachChangeCanBeUndone()
    {
        EffTuningPlan plan = EffModTuning.Plan(Mod, [new("KeySwitch1", "外套", "ctrl+l", "1"), new("KeySwitch2", Default: "2")]);
        Assert.Equal(Ini, File.ReadAllText(IniPath));
        EffModTuning.Apply(plan, Backups);
        string changed = Ini.Replace("key=ALT+1", "key=CTRL+L").Replace("label=toggle_1", "label=外套").Replace("type=int\r\ndefault=0", "type=int\r\ndefault=1").Replace("variable=$hat\r\ndefault=0", "variable=$hat\r\ndefault=2");
        Assert.Equal(changed, File.ReadAllText(IniPath));
        string panel = File.ReadAllText(Path.Combine(Mod, "studio_panel.json"));
        Assert.Contains("\"label\": \"外套\"", panel, StringComparison.Ordinal);
        Assert.Contains("\"label\": \"2\"", panel, StringComparison.Ordinal);

        EffModTuning.Apply(EffModTuning.Plan(Mod, [new("KeySwitch2", "帽子")]), Backups);
        for (int left = 2; left > 0; left--)
        {
            (EffTuningPlan undo, string backup) = Assert.NotNull(EffModTuning.Undo(Mod, Backups));
            EffModTuning.ApplyUndo(undo, backup);
        }
        Assert.Equal(Ini, File.ReadAllText(IniPath));
        Assert.Equal(Panel, File.ReadAllText(Path.Combine(Mod, "studio_panel.json")));
        Assert.Null(EffModTuning.Undo(Mod, Backups));
    }

    [Theory]
    [InlineData("KeySwitch9", "a", null, null)]
    [InlineData("KeySwitch3", "a", null, null)]
    [InlineData("KeySwitch1", "a\n[Mod]", null, null)]
    [InlineData("KeySwitch1", "", null, null)]
    [InlineData("KeySwitch1", null, "CTRL+J", null)]
    [InlineData("KeySwitch1", null, "J+CTRL", null)]
    [InlineData("KeySwitch1", null, "NOTAKEY", null)]
    [InlineData("KeySwitch1", null, "CTRL+L\ncommand=run", null)]
    [InlineData("KeySwitch1", null, null, "7")]
    public void WhatDoesNotFitIsRefused(string id, string? name, string? key, string? first)
        => Assert.Throws<ArgumentException>(() => EffModTuning.Plan(Mod, [new(id, name, key, first)]));

    [Fact]
    public void TwoSwitchesCanTradeKeysAndNothingIsWrittenOverALaterChange()
    {
        EffTuningPlan plan = EffModTuning.Plan(Mod, [new("KeySwitch1", Key: "CTRL+J"), new("KeySwitch2", Key: "ALT+1")]);
        Assert.Equal(2, plan.Changed.Count);
        File.AppendAllText(IniPath, "; by hand\r\n", Encoding.UTF8);
        Assert.Throws<IOException>(() => EffModTuning.Apply(plan, Backups));
        Assert.Empty(EffModTuning.Plan(Mod, [new("KeySwitch1", "toggle_1")]).Changed);

        EffModTuning.Apply(EffModTuning.Plan(Mod, [new("KeySwitch1", "coat")]), Backups);
        File.AppendAllText(IniPath, "; by hand\r\n");
        Assert.Throws<ArgumentException>(() => EffModTuning.Undo(Mod, Backups));
    }
}
