using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Absf;
using IfYouGazeLongIntoAbyss3.Automation.Unity;
using IfYouGazeLongIntoAbyss3.Reappraisal.Core;
using Project;
using Project.Common;
using Project.Equipment;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Outgame.EquipmentDetail;
using Project.Party.EquipmentSelect;
using Project.User;
using UnityEngine;
using Token = Il2CppSystem.Threading.CancellationToken;
using ListView = Project.Equipment.List.SubViewController;
using Enchants = Il2CppSystem.Collections.Generic.List<Project.User.IEquipmentEnchantmentData>;
using Slots = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Project.Equipment.EquipmentDetailEnchantView>;

namespace IfYouGazeLongIntoAbyss3.Reappraisal.Unity;

internal sealed record Binding(WashItem Item, EquipmentModel Model, Component Root, AppButton? Button, long Group, long Row)
{
    internal int Index => Item.Slot - 1;
    internal bool Same(EquipmentModel? model) => model != null && model.TId == Model.TId &&
        model.ContentType == Model.ContentType && model.ContentId == Model.ContentId;
    internal bool Owns(EquipmentAppraisalPopupController? owner) =>
        owner != null && Same(owner._model) && owner._enchantIndex == Index;

    internal bool StillBound()
    {
        if (Root == null || !Root.gameObject.activeInHierarchy) return false;
        if (Root.TryCast<ListView>() is { } list)
            return list.ListMode == Project.Equipment.List.EquipmentListMode.Default &&
                list._selectTId == Model.TId && Same(list._equipmentModel);
        if (Root.GetInstanceID() == AppraisalHooks.Detail) return Same(AppraisalHooks.Standalone);
        return Root.GetInstanceID() == AppraisalHooks.Comparison &&
            Same(Item.Side == "当前" ? AppraisalHooks.Equipped : AppraisalHooks.Selected);
    }
}

internal static class EquipmentReader
{
    private static readonly Dictionary<long, Choice[]> Catalog = new();
    internal static string Clean(string? text) => Regex.Replace(text ?? "", "<[^>]+>", "").Trim();

    internal static List<Binding> Read(EquipmentDataStore store)
    {
        var found = new List<Binding>();
        var top = GameStateObserver.ResolveTopMostPopup();
        if (top != null)
        {
            if (top.IsClosing) return found;
            if (top.TryCast<EquipmentSelectConfirmPopup>() is { } p && p.GetInstanceID() == AppraisalHooks.Comparison)
            {
                Add(p, "候选", AppraisalHooks.Selected, p._select?._detailView?._enchantViews);
                Add(p, "当前", AppraisalHooks.Equipped, p._equipping?._detailView?._enchantViews);
            }
            else if (top.TryCast<EquipmentDetailPopup>() is { } d && d.GetInstanceID() == AppraisalHooks.Detail)
                Add(d, "详情", AppraisalHooks.Standalone, d._enchantViews);
        }
        else
        {
            var lists = Resources.FindObjectsOfTypeAll<ListView>();
            for (int i = 0; i < lists.Length; i++)
            {
                var list = lists[i];
                if (list != null && list.isActiveAndEnabled && list._equipmentModel != null &&
                    list._selectTId == list._equipmentModel.TId && list.ListMode == Project.Equipment.List.EquipmentListMode.Default &&
                    list._equipmentDetailView != null && list._equipmentDetailView.isActiveAndEnabled)
                    Add(list, "列表", list._equipmentModel, list._equipmentDetailView._enchantViews);
            }
        }
        return found;

        void Add(Component root, string side, EquipmentModel? model, Slots? views)
        {
            if (model == null || model.TId <= 0 || views == null) return;
            var data = store.GetEquipmentData(model.ContentType, model.TId);
            if (data == null || data.TableId != model.TId || data.MasterId != model.ContentId) return;
            var map = store.GetEnchantmentMap(model.ContentType, model.TId);
            var groups = data.EnchantGroupIds;
            var ids = model.EnchantGroupIds;
            if (groups == null || ids == null || groups.Length != ids.Length || map == null) return;
            var current = new List<string>();
            int slot = 0;
            long group = 0, row = 0;
            AppButton? button = null;
            for (int i = 0; i < groups.Length; i++)
            {
                if (groups[i] != ids[i]) return;
                if (!map.TryGetValue(groups[i], out var effects) || effects == null || effects.Count == 0)
                {
                    current.Add("未鉴定");
                    continue;
                }
                var vm = EnchantViewModel.Create(effects, Token.None);
                current.Add(Clean(vm?.description ?? vm?.name));
                if (vm == null || !vm.isReappraisalByEntity || !effects[0].IsAppraisalEnchant ||
                    i >= views.Length || views[i] == null) continue;
                var b = views[i]._reappraisalButton;
                if (!GameStateObserver.IsButtonClickable(b) || !b.IsInteractable()) continue;
                if (slot != 0) return;
                row = GroupRow(model, groups[i], i);
                if (row <= 0) continue;
                group = groups[i];
                slot = i + 1;
                button = b;
            }
            var choices = slot > 0 ? Choices(group) : Array.Empty<Choice>();
            string key = $"{root.GetInstanceID()}/{side}/{(int)model.ContentType}/{model.TId}/{slot}/{group}";
            var item = new WashItem(key, side, model.Name, model.Rank, model.ParamType.ToString(),
                model.ParamValue, slot, current.ToArray(), choices);
            found.Add(new(item, model, root, button, group, row));
        }
    }

    // The current master's only appraisal-enabled rows are weapons.
    private static long GroupRow(EquipmentModel model, long group, int index)
    {
        var rows = Engine.Get<MasterDataStore>().GetCache<MWeaponEnchantmentGroups>();
        for (int i = 0; i < rows.Length; i++)
        {
            var r = rows[i];
            if (r.m_weapon_id == model.ContentId && r.enchantment_group_no == group &&
                r.order == index + 1 && r.is_appraisal == 1) return r.id;
        }
        return 0;
    }

    private static Choice[] Choices(long group)
    {
        if (Catalog.TryGetValue(group, out var cached)) return cached;
        var rows = Engine.Get<MasterDataStore>().GetCache<MEnchantmentGroups>();
        var result = new List<Choice>();
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (row.enchantment_group_no != group || row.weight <= 0) continue;
            int no = checked((int)row.enchantment_no);
            var levels = EnchantViewModel.GetLotteryQualities(no);
            if (levels == null || levels.Count == 0) continue;
            int[] qualities = new int[levels.Count];
            for (int j = 0; j < levels.Count; j++) qualities[j] = levels[j];
            var vm = EnchantViewModel.CreateLotteryRangeModel(no, qualities.Max(), Token.None);
            if (vm != null) result.Add(new(no, Clean(vm.name), Clean(vm.description), qualities));
        }
        var choices = result.ToArray();
        if (choices.Length > 0) Catalog[group] = choices;
        return choices;
    }

    internal static string Fingerprint(Enchants effects)
    {
        var parts = new List<string>();
        for (int i = 0; i < effects.Count; i++)
        {
            var e = effects[i];
            parts.Add($"{e.AbilityOrder}/{e.EnchantmentNo}/{e.EnchantmentAbilityNo}/{e.MAbilityEffectId}/{e.AbilityEffectLevel}");
        }
        parts.Sort(StringComparer.Ordinal);
        return string.Join("|", parts);
    }

    internal static Roll? Pending(EquipmentDataStore store, Binding target)
    {
        var pool = store.GetLotteryEnchantmentData();
        if (pool.Count == 0) return null;
        var effects = new Enchants();
        var first = pool[0];
        for (int i = 0; i < pool.Count; i++)
        {
            var r = pool[i];
            if (r.ContentType != target.Model.ContentType || r.TEquipmentId != target.Model.TId ||
                r.MEquipmentEnchantmentGroupId != target.Row || r.EnchantmentGroupNo != target.Group ||
                r.GetEnchantmentIndex() != target.Index || r.EnchantmentNo != first.EnchantmentNo ||
                r.QualityType != first.QualityType) throw new InvalidOperationException("待确认结果不属于本次洗练");
            effects.Add(r.Cast<IEquipmentEnchantmentData>());
        }
        var choice = target.Item.Choices.FirstOrDefault(c => c.No == first.EnchantmentNo);
        if (choice == null || !choice.Qualities.Contains(first.QualityType))
            throw new InvalidOperationException("未知词条或品质");
        var vm = EnchantViewModel.Create(effects, Token.None);
        return new(choice.No, first.QualityType, Clean(vm?.description ?? choice.Name), Fingerprint(effects));
    }
}
