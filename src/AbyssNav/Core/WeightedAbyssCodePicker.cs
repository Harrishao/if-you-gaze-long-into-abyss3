using System;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public sealed class WeightedAbyssCodePicker : IAbyssCodePicker
{
    private readonly Func<AbyssMode, AbyssCodePolicyProfile?> _profileProvider;
    private readonly Func<AbyssCodeCatalogIndex?> _catalogProvider;

    public WeightedAbyssCodePicker(
        Func<AbyssMode, AbyssCodePolicyProfile?> profileProvider,
        Func<AbyssCodeCatalogIndex?> catalogProvider)
    {
        _profileProvider = profileProvider ?? throw new ArgumentNullException(nameof(profileProvider));
        _catalogProvider = catalogProvider ?? throw new ArgumentNullException(nameof(catalogProvider));
    }

    public WeightedAbyssCodePicker(
        AbyssCodePolicyStore policyStore,
        Func<AbyssCodeCatalogIndex?> catalogProvider)
        : this(
            mode => (policyStore ?? throw new ArgumentNullException(nameof(policyStore))).GetSnapshot().GetProfile(mode),
            catalogProvider)
    {
        if (policyStore == null)
        {
            throw new ArgumentNullException(nameof(policyStore));
        }
    }

    public AbyssCodePickDecision PickCode(AbyssCodePickContext context)
    {
        if (context?.SelectSnapshot == null)
        {
            return CreatePauseWithDiagnostic("缺少代码选择弹窗快照（SelectSnapshot），已暂停");
        }

        AbyssMode mode = context.SelectSnapshot.Mode;
        AbyssCodePolicyProfile? profile = _profileProvider(mode);
        if (profile == null)
        {
            return CreatePauseWithDiagnostic($"缺少模式 {mode.ToKey()} 的代码抓取策略配置，已暂停");
        }

        AbyssCodeCatalogIndex? catalog = _catalogProvider();
        if (catalog == null)
        {
            return CreatePauseWithDiagnostic("缺少深渊代码目录索引（AbyssCodeCatalogIndex），已暂停");
        }

        return AbyssCodeScoringEngine.Evaluate(context.SelectSnapshot, profile, catalog, context.Telemetry).Decision;
    }

    public AbyssCodePickDecision PickReplaceTarget(AbyssCodeReplaceContext context)
    {
        if (context == null)
        {
            return CreatePauseWithDiagnostic("缺少替换上下文（AbyssCodeReplaceContext），已暂停");
        }

        AbyssCodePolicyProfile? profile = _profileProvider(context.Mode);
        if (profile == null)
        {
            return CreatePauseWithDiagnostic($"缺少模式 {context.Mode.ToKey()} 的代码抓取策略配置，已暂停");
        }

        AbyssCodeCatalogIndex? catalog = _catalogProvider();
        if (catalog == null)
        {
            return CreatePauseWithDiagnostic("缺少深渊代码目录索引（AbyssCodeCatalogIndex），已暂停");
        }

        return AbyssCodeScoringEngine.EvaluateReplaceOnly(context, profile, catalog).Decision;
    }

    private static AbyssCodePickDecision CreatePauseWithDiagnostic(string reason)
    {
        AbyssCodePickDecision decision = AbyssCodePickDecision.Pause(reason);
        decision.Diagnostics.Add(reason);
        return decision;
    }
}
