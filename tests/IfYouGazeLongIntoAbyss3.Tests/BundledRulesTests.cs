using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests;

public sealed class BundledRulesTests : IDisposable
{
    private readonly string _plugin = Directory.CreateTempSubdirectory("iyglia3-rules-").FullName;
    private string Data => Path.Combine(_plugin, "data");
    private string Bundle => Path.Combine(_plugin, "default-rules.json");
    private string Policy => Path.Combine(Data, "abyss-code-policy.json");
    private string Abyss => Path.Combine(Data, "abyss-sl-rules.json");
    private string General => Path.Combine(Data, "general-sl-rules.json");

    public void Dispose() => Directory.Delete(_plugin, recursive: true);

    [Fact]
    public void FreshInstall_LoadsTheSnapshotThroughAllThreeStores()
    {
        var warnings = new List<string>();
        BundledRules.InstallMissing(_plugin, Data, warnings.Add);
        Assert.Equal(3, Directory.GetFiles(Data).Length);
        var abyss = new AbyssSlRulesStore(Abyss).Load(warnings.Add);
        Assert.Equal(new[] { true, false }, abyss.Nether1.Select(r => r.Enabled));
        Assert.Equal("装备袋", Assert.Single(abyss.Nether2).Name);
        Assert.All(abyss.Nether1.Concat(abyss.Nether2), r => Assert.Empty(SlRuleValidator.ValidateRule(r)));
        var general = Assert.Single(new GeneralSlRulesStore(General).Load(warnings.Add).Rules);
        Assert.False(general.Enabled);
        Assert.Equal("R4/R5绿衣", general.Name);
        Assert.Empty(SlRuleValidator.ValidateGeneralRule(general));
        var policy = new AbyssCodePolicyStore(Policy).Load(warnings.Add);
        Assert.Equal(5, policy.Presets.Count);
        foreach (var mode in new[] { "nether1", "nether2" })
        {
            var active = policy.Presets.Single(p => p.Id == policy.ActivePresetIds[mode]);
            Assert.Equal("优先研究点，随后战力优先", active.Name);
            Assert.Equal(100, active.Profile.Meta.ResearchPoint);
            var combat = policy.Presets.Single(p => p.SourceMode == mode && p.Name == "不拿研究点，战力优先");
            Assert.Equal(0, combat.Profile.Meta.ResearchPoint);
        }
        Assert.Empty(warnings);
    }

    [Fact]
    public void Upgrade_UsesExternalBundleOnlyForMissingFilesAndPreservesLegacyMigration()
    {
        Directory.CreateDirectory(Data);
        File.WriteAllText(Policy, "existing policy");
        File.WriteAllText(Path.Combine(Data, "general-sl-condition.json"), "{}");
        File.WriteAllText(Bundle, """
            {"abyssSl":{"schemaVersion":1,"nether1":[],"nether2":[]},
             "codePolicy":{},"generalSl":{"schemaVersion":2,"rules":[]}}
            """);
        BundledRules.InstallMissing(_plugin, Data);
        Assert.Empty(new AbyssSlRulesStore(Abyss).Load().Nether1);
        Assert.Equal("existing policy", File.ReadAllText(Policy));
        Assert.False(File.Exists(General));
        File.WriteAllText(Abyss, "edited rules");
        File.WriteAllText(General, "user rules");
        BundledRules.InstallMissing(_plugin, Data);
        Assert.Equal("edited rules", File.ReadAllText(Abyss));
        Assert.Equal("user rules", File.ReadAllText(General));
    }

    [Fact]
    public void CorruptBundle_ReportsWarningWithoutReplacingUserData()
    {
        Directory.CreateDirectory(Data);
        File.WriteAllText(Policy, "existing policy");
        File.WriteAllText(Bundle, "{");
        var warnings = new List<string>();
        BundledRules.InstallMissing(_plugin, Data, warnings.Add);
        Assert.NotEmpty(warnings);
        Assert.Equal("existing policy", File.ReadAllText(Policy));
    }
}
