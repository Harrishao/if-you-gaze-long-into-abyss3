using System;
using System.Threading;
using HarmonyLib;
using Project;
using Project.Api;
using Project.Common;
using Project.Equipment;
using Project.Outgame.EquipmentDetail;
using Project.Party;
using Project.Party.EquipmentSelect;
using Project.User;

namespace IfYouGazeLongIntoAbyss3.Reappraisal.Unity;

// Retain only the last binding for each kind of popup. Never infer ownership from translated captions.
internal static class AppraisalHooks
{
    internal static int Comparison, Detail, Ticket, Result;
    private static int _epoch;
    internal static int Epoch => Volatile.Read(ref _epoch);
    internal static EquipmentModel? Equipped, Selected, Standalone;
    internal static EquipmentAppraisalPopupController? TicketOwner, ResultOwner;
    internal static bool Ready { get; private set; }

    internal static void Install()
    {
        var harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".appraisal");
        void Bind<T>(string method, string patch, Type[]? parameters = null)
        {
            var original = AccessTools.DeclaredMethod(typeof(T), method, parameters) ?? throw new MissingMethodException(method);
            harmony.Patch(original, postfix: new HarmonyMethod(typeof(AppraisalHooks), patch));
        }
        try
        {
            Bind<EquipmentSelectConfirmPopup>(nameof(EquipmentSelectConfirmPopup.UpdateView), nameof(Compare));
            Bind<EquipmentDetailPopup>(nameof(EquipmentDetailPopup.Setup), nameof(ShowDetail));
            Bind<EquipmentReAppraisalConfirmPopupController>("InitializePopup", nameof(ShowTicket));
            // The reappraisal subflow sets up events and calls popup.Initialize directly.
            Bind<EquipmentAppraisalPopupController>("SetupPopupEvent", nameof(ShowResult));
            Bind<UserData>(nameof(UserData.Apply), nameof(Applied), new[] { typeof(RecordEntity) });
            Ready = true;
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[洗练] 绑定失败，已禁用自动洗练 {ex}"); }
    }

    private static void Compare(EquipmentSelectConfirmPopup __instance, EquipmentDetailModel __0, EquipmentDetailModel __1)
    {
        Comparison = 0;
        try
        {
            Equipped = __0?.EquipmentModel;
            Selected = __1?.EquipmentModel;
            Comparison = __instance.GetInstanceID();
        }
        catch (Exception ex) { Warn(ex); }
    }

    private static void ShowDetail(EquipmentDetailPopup __instance, EquipmentModel __0)
    {
        Detail = 0;
        try { Standalone = __0; Detail = __instance.GetInstanceID(); }
        catch (Exception ex) { Warn(ex); }
    }

    // Verify the ticket callback belongs to this reappraisal flow.
    private static void ShowTicket(EquipmentReAppraisalConfirmPopupController __instance, EquipmentReAppraisalConfirmPopup __0)
    {
        TicketOwner = null;
        try
        {
            Ticket = __0.GetInstanceID();
            TicketOwner = __instance._onConfirm?.m_target?
                .TryCast<EquipmentAppraisalPopupController.__c__DisplayClass21_0>()?.__4__this;
        }
        catch (Exception ex) { Warn(ex); }
    }

    private static void ShowResult(EquipmentAppraisalPopupController __instance, EquipmentAppraisalPopup __0)
    {
        ResultOwner = null;
        try { Result = __0.GetInstanceID(); ResultOwner = __instance; }
        catch (Exception ex) { Warn(ex); }
    }

    // EquipmentAppraisalPopup.AppraisedView(bool) has CallerCount(0) in GameAssembly.dll
    // and is inlined into SetLotteryEnchantViewAsync.MoveNext. Advance Epoch from UserData.Apply;
    // ownership and enchantment validation remain in EquipmentReader.Pending.
    private static void Applied(RecordEntity? __0)
    {
        if (!WashHost.Active) return;
        try
        {
            var up = __0?.t_appraisal_result_pools?.up;
            if (up == null || up.Length == 0) return;
            Interlocked.Increment(ref _epoch);
        }
        catch (Exception ex) { Warn(ex); }
    }

    private static void Warn(Exception ex) => Plugin.Log.LogWarning($"[洗练] 读取界面失败 {ex.Message}");
}
