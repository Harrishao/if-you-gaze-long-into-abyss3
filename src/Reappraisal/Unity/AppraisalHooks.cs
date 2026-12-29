using System;
using HarmonyLib;
using IfYouGazeLongIntoAbyss3.Reappraisal.Core;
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
    internal static volatile WashReceipt? Receipt;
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

    // AppraisedView can be skipped even when the popup is visible and the ticket was spent.
    private static void Applied(RecordEntity? __0)
    {
        if (!WashHost.Active) return;
        try
        {
            var up = __0?.t_appraisal_result_pools?.up;
            if (up == null || up.Length == 0) return;
            var effects = new WashEffect[up.Length];
            for (int i = 0; i < up.Length; i++)
            {
                var r = up[i];
                effects[i] = new(r.content_type, r.t_equipment_id, r.m_equipment_enchantment_group_id,
                    r.enchantment_group_no, r.enchantment_no, r.enchantment_ability_no, r.m_ability_effect_id, r.level);
            }
            Receipt = new((Receipt?.Epoch ?? 0) + 1, WashEffect.Fingerprint(effects));
        }
        catch (Exception ex) { Warn(ex); }
    }

    private static void Warn(Exception ex) => Plugin.Log.LogWarning($"[洗练] 读取界面失败 {ex.Message}");
}
