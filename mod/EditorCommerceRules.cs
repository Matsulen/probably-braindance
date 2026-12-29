using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    internal sealed class EditorStockProduct
    {
        internal string Id { get; }
        internal string Label { get; }
        private readonly Func<int> price;
        internal int Price => price();
        internal EditKind Edit { get; }
        internal string TraitLabel => Edit == EditKind.BiancaStyle ? "bianca_style" :
            ExpandedTraits.IsEdit(Edit) ? Label + "_effect" : IsChip ? "edit_effect_" + Edit : Label;
        internal bool IsChip => Edit != EditKind.None;
        internal bool IsAdvertising => Edit == EditKind.ExplicitAdvertising || Edit == EditKind.HiddenAdvertising;

        // Harmony can initialize this catalog before the mod assets callback loads Balance.cfg.
        internal EditorStockProduct(string id, string label, Func<int> price, EditKind edit = EditKind.None)
        { Id = id; Label = label; this.price = price; Edit = edit; }
    }

    internal static class EditorCommerceRules
    {
        internal static int JacksonChance => Balance.Int("stock.jackson_editor_chance", 20, 0, 100, "杰克逊博士刷出额外编辑设备／芯片的概率（%）");
        internal static int CopierPrice => Balance.Int("items.copier_price", 1200, 1, 1000000, "超梦复制机基础价（信用点）");
        internal static int EditorPrice => Balance.Int("items.editor_price", 500, 1, 1000000, "超梦编辑器基础价（信用点）");
        internal const string ComputeModuleId = "braindance_advanced_compute_module";
        internal static readonly EditorStockProduct ComputeModule = new EditorStockProduct(ComputeModuleId,
            "advanced_compute_module", () => Balance.Int("items.advanced_compute_module_price", 250, 1, 1000000, "先进计算模组基础价（信用点）"));
        internal const string ProgramId = "braindance_programmable_edit_chip";
        internal const string DenoiseId = "braindance_edit_chip_test";
        internal const string RentalId = "braindance_rental_chip";
        internal const string RemoveRentalId = "braindance_remove_rental_chip";
        internal static readonly EditorStockProduct Programmable = new EditorStockProduct(ProgramId,
            "program_chip_name", () => Balance.Int("items.chip_programmable_price", 400, 1, 1000000, "可编程超梦编辑芯片基础价（信用点）"));
        internal static int ProgrammableChance => Balance.Int("stock.jackson_programmable_chance", 8, 0, 100,
            "杰克逊博士独立出售可编程超梦编辑芯片的概率（%）。");
        internal const string RoughCutChipId = "braindance_rough_cut_chip";
        internal const string AutoRoughCutChipId = "braindance_auto_rough_cut_chip";
        internal static readonly EditorStockProduct AutoRoughCut =
            new EditorStockProduct(AutoRoughCutChipId, "auto_rough_cut_chip",
                () => Balance.Int("items.chip_auto_rough_cut_price", 500, 1, 1000000, "自动粗剪芯片基础售价（信用点）。"), EditKind.RoughCut);
        internal static bool IsRoughCutChip(string id) => id == RoughCutChipId || id == AutoRoughCutChipId;
        internal static readonly EditorStockProduct RoughCutStarter =
            new EditorStockProduct(RoughCutChipId, "rough_cut_chip", () => Balance.Int("items.chip_rough_cut_price", 100, 0, 1000000, "赠送的粗剪芯片基础价值。"), EditKind.RoughCut);
        internal const string BiancaChipId = "braindance_bianca_signature_edit";
        internal static readonly EditorStockProduct BiancaReward =
            new EditorStockProduct(BiancaChipId, "bianca_chip_name", () => Balance.Int("items.chip_bianca_price", 750, 0, 1000000, "剧情奖励比安卡剪辑芯片基础价值。"), EditKind.BiancaStyle);
        internal const string ShellPrinterId = "braindance_shell_printer";
        internal static int ShellPrinterPrice => Balance.Int("machines.shell_printer.price",300,1,1000000,"Shell printer base price.");
        internal static readonly EditorStockProduct ShellPrinterStock =
            new EditorStockProduct(ShellPrinterId, "shell_printer", () => ShellPrinterPrice);
        internal static readonly IReadOnlyList<EditorStockProduct> Machines = Array.AsReadOnly(new[]
        {
            new EditorStockProduct("braindance_duplicator", "machine", () => CopierPrice),
            new EditorStockProduct("braindance_editor", "editor", () => EditorPrice),
            ShellPrinterStock
        });
        internal static readonly IReadOnlyList<EditorStockProduct> Chips = Array.AsReadOnly(new[]
        {
            new EditorStockProduct(DenoiseId, "denoise_chip", () => Balance.Int("items.chip_denoise_price", 250, 1, 1000000, "降噪芯片基础价（信用点）"), EditKind.Denoise),
            new EditorStockProduct("braindance_mosaic_chip_test", "mosaic_chip", () => Balance.Int("items.chip_mosaic_price", 750, 1, 1000000, "马赛克芯片基础价（信用点）"), EditKind.Mosaic),
            new EditorStockProduct("braindance_stabilization_chip", "stabilization_chip", () => Balance.Int("items.chip_stabilization_price", 250, 1, 1000000, "稳像芯片基础价（信用点）"), EditKind.Stabilization),
            new EditorStockProduct("braindance_dolby_chip", "dolby_chip", () => Balance.Int("items.chip_dolby_price", 450, 1, 1000000, "杜比音质芯片基础价（信用点）"), EditKind.Dolby),
            new EditorStockProduct("braindance_premium_edit_chip", "premium_edit_chip", () => Balance.Int("items.chip_premium_edit_price", 600, 1, 1000000, "优质剪辑芯片基础价（信用点）"), EditKind.PremiumEdit),
            new EditorStockProduct("braindance_explicit_ad_chip", "explicit_ad_chip", () => Balance.Int("items.chip_explicit_ad_price", 100, 1, 1000000, "显式广告芯片基础价（信用点）"), EditKind.ExplicitAdvertising),
            new EditorStockProduct("braindance_hidden_ad_chip", "hidden_ad_chip", () => Balance.Int("items.chip_hidden_ad_price", 300, 1, 1000000, "隐蔽植入芯片基础价（信用点）"), EditKind.HiddenAdvertising),
            new EditorStockProduct(RentalId, "rental_edit_standard", () => Balance.Int("items.chip_rental_price", 100, 1, 1000000, "出租芯片基础价（信用点）"), EditKind.Rental),
            new EditorStockProduct("braindance_tracked_rental_chip", "rental_edit_tracked", () => Balance.Int("items.chip_tracked_rental_price", 500, 1, 1000000, "追踪出租芯片基础价（信用点）"), EditKind.TrackedRental),
            new EditorStockProduct(RemoveRentalId, "rental_edit_remove", () => Balance.Int("items.chip_remove_rental_price", 500, 1, 1000000, "解除出租芯片基础价（信用点）"), EditKind.RemoveRental)
        }.Concat(ExpandedTraits.Edits.Select(def => new EditorStockProduct(
            "braindance_edit_" + def.Slug + "_chip", "edit_chip_" + def.Slug,
            () => Balance.Int("items.chip_" + def.Slug + "_price", 50 + 2 * def.Value, 1, 1000000, "芯片基础价值及无修正时的商人报价。"), def.Kind))).ToArray());
        // Keep the old random pool and its draw order intact. Guarantees only supplement it.
        internal static readonly EditorStockProduct[] Essentials = Chips.Where(p =>
            p.Edit == EditKind.Denoise || p.Edit == EditKind.Rental || p.Edit == EditKind.RemoveRental).ToArray();
        internal static int EssentialBit(string id) => id switch
        {
            DenoiseId => 1, RentalId => 2, RemoveRentalId => 4, _ => 0
        };
        // Gift chips are registered for editing and saves without adding them to shop pools.
        internal static readonly IReadOnlyList<EditorStockProduct> RegisteredChips =
            Array.AsReadOnly(Chips.Concat(new[] { RoughCutStarter, AutoRoughCut, BiancaReward }).ToArray());
        internal static readonly IReadOnlyList<EditorStockProduct> NormalChips = Array.AsReadOnly(Chips.Where(p => !p.IsAdvertising).ToArray());
        internal static readonly IReadOnlyList<EditorStockProduct> AdvertisingChips = Array.AsReadOnly(Chips.Where(p => p.IsAdvertising).ToArray());

        private static readonly IReadOnlyDictionary<string, EditorStockProduct> ById =
            RegisteredChips.ToDictionary(x => x.Id, StringComparer.Ordinal);
        internal static bool TryGetChip(string? id, out EditorStockProduct product)
        {
            if (id != null) return ById.TryGetValue(id, out product!);
            product = null!;
            return false;
        }

        private static readonly IReadOnlyList<EditorStockProduct> UnlicensedMachines =
            Machines.Where(p => p.Id != "braindance_duplicator").ToArray();

        internal static bool JacksonRoll(int trialRoll) => trialRoll >= 0 && trialRoll < JacksonChance;

        internal static EditorStockProduct[] JacksonBatch(int trialRoll, Func<int, int> choose, bool copyLicensed = true)
        {
            if (!JacksonRoll(trialRoll)) return Array.Empty<EditorStockProduct>();
            var chips = new List<EditorStockProduct>(3);
            if (!DrawNormalChips(2, choose, NormalChips.ToList(), chips)) return Array.Empty<EditorStockProduct>();
            if (trialRoll >= Balance.Int("stock.jackson_machine_chance", 5, 0, 100, "杰克逊额外设备同一次抽签的上限（%，仍受芯片库存概率限制）")) return chips.ToArray();
            var machines = copyLicensed ? Machines : UnlicensedMachines;
            int device = choose(machines.Count);
            if (device < 0 || device >= machines.Count) return Array.Empty<EditorStockProduct>();
            chips.Add(machines[device]);
            return chips.ToArray();
        }

        internal static EditorStockProduct[] RetiredStock(Func<int, int> choose, bool copyLicensed = true,
            ISet<string>? owned = null)
        {
            // Like the retired gunsmith: a base assortment plus independent chances for extras.
            int guaranteed = Math.Min(NormalChips.Count, Balance.Int("stock.retired_editor_guaranteed_chips", 6, 0, 8,
                "退休超梦编辑师每次保底的不同芯片数量"));
            int extraChance = Balance.Int("stock.retired_editor_extra_chip_chance", 40, 0, 100,
                "退休超梦编辑师未抽到的普通芯片各自额外出现的概率（%）");
            int limit = Math.Max(guaranteed, Math.Min(NormalChips.Count, Balance.Int("stock.retired_editor_max_chips", 8, 0, 8,
                "退休超梦编辑师每次最多带来的不同芯片数量")));
            var remaining = NormalChips.ToList();
            var chips = new List<EditorStockProduct>(limit);
            if (!DrawNormalChips(guaranteed, choose, remaining, chips)) return Array.Empty<EditorStockProduct>();
            while (remaining.Count > 0 && chips.Count < limit && extraChance > 0)
            {
                int at = choose(remaining.Count);
                if (at < 0 || at >= remaining.Count) return Array.Empty<EditorStockProduct>();
                var chip = remaining[at];
                remaining.RemoveAt(at);
                int roll = choose(100);
                if (roll < 0 || roll >= 100) return Array.Empty<EditorStockProduct>();
                if (roll < extraChance) chips.Add(chip);
            }
            // Failed extra rolls are still eligible replacements. Restore catalog order
            // before drawing, keeping the same random bounds, draw count and assortment size.
            if (owned != null && owned.Count > 0)
            {
                remaining.Clear();
                for (int i = 0; i < NormalChips.Count; i++)
                {
                    var chip = NormalChips[i];
                    if (!owned.Contains(chip.Id) && !chips.Contains(chip)) remaining.Add(chip);
                }
                for (int i = 0; i < chips.Count && remaining.Count > 0; i++)
                {
                    if (!owned.Contains(chips[i].Id)) continue;
                    int at = choose(remaining.Count);
                    if (at < 0 || at >= remaining.Count) return Array.Empty<EditorStockProduct>();
                    chips[i] = remaining[at];
                    remaining.RemoveAt(at);
                }
            }
            // Stable partition: the first available counter spaces go to missing recipes.
            var machines = copyLicensed ? Machines : UnlicensedMachines;
            var stock = new EditorStockProduct[machines.Count + chips.Count];
            int next = 0;
            for (int i = 0; i < machines.Count; i++) stock[next++] = machines[i];
            foreach (var chip in chips)
                if (owned == null || !owned.Contains(chip.Id)) stock[next++] = chip;
            if (owned != null)
                foreach (var chip in chips)
                    if (owned.Contains(chip.Id)) stock[next++] = chip;
            return stock;
        }

        private static bool DrawNormalChips(int count, Func<int, int> choose,
            List<EditorStockProduct> pool, List<EditorStockProduct> result)
        {
            for (int i = 0; i < count; i++)
            {
                int at = choose(pool.Count);
                if (at < 0 || at >= pool.Count) return false;
                result.Add(pool[at]);
                pool.RemoveAt(at);
            }
            return true;
        }

        internal static int RetiredFirstDueOnUnlock(int unlockDay, int firstDue, int lastFulfilledDay) =>
            firstDue >= 0 || lastFulfilledDay >= 0 || unlockDay < 0 || unlockDay == int.MaxValue
                ? firstDue : unlockDay + 1;

        // An older unlocked save may not contain an unlock timestamp. Its first open day is
        // the only date we can establish without charging the player or backdating a visit.
        internal static int RetiredFirstDueOnOpening(int day, int firstDue, int lastFulfilledDay) =>
            firstDue >= 0 || lastFulfilledDay >= 0 || day < 0 ? firstDue : day;

        internal static bool CanOfferRetired(bool unlocked, int day, int firstDue, int lastFulfilledDay)
        {
            if (!unlocked || day < 0) return false;
            if (lastFulfilledDay < 0) return firstDue >= 0 && day >= firstDue;
            // StoreCalendar.GetDayOfWeek uses dayCounter % 7; Thursday is 4.
            return day > lastFulfilledDay && day % 7 == 4;
        }

        internal static bool MayQueueRetired(bool unlocked, int day, int firstDue, int lastFulfilledDay,
            bool queuedOrCurrent) =>
            !queuedOrCurrent && CanOfferRetired(unlocked, day, firstDue, lastFulfilledDay);
    }
}
