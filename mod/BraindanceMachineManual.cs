using System;
using UnityEngine;

namespace BraindanceExpansion
{
    internal static class BraindanceMachineManual
    {
        internal const string CopierId = "braindance_expansion_copier_manual";
        internal const string EditorId = "braindance_expansion_editor_manual";
        internal const string CutterId = "braindance_expansion_rough_cutter_manual";
        internal const string PrinterId = "braindance_expansion_shell_printer_manual";
        private const string IssuedTag = "braindance_expansion.machine_manual_issued_v1";
        private const string CloseButton = "bd-machine-manual-close";
        private const int Width = 490;
        private const int Height = 330;
        private static PaperUI? openManual;
        private static ModLog? log;

        internal static void Enable(ModLog? logger)
        {
            log = logger;
            ModHook.OnGameLoadedInit += Close;
        }

        internal static void Disable()
        {
            ModHook.OnGameLoadedInit -= Close;
            Close();
            log = null;
        }

        internal static void Register(ModItemDirectory dir)
        {
            dir.Add(CopierId, () => Create(CopierId, "bd_machine_copier_manual_title", "bd_machine_copier_manual_body"));
            dir.Add(EditorId, () => Create(EditorId, "bd_machine_editor_manual_title", "bd_machine_editor_manual_body"));
            dir.Add(CutterId, () => Create(CutterId, "bd_machine_cutter_manual_title", "bd_machine_cutter_manual_body"));
            dir.Add(PrinterId, () => Create(PrinterId, "bd_machine_printer_manual_title", "bd_machine_printer_manual_body"));
        }

        internal static GameSlotInventory CreateSlot(string manualId)
        {
            var note = new GameSlotInventory();
            MachineHelper.SetupManualSlot(note);
            // Retain the original note glyph and dedicated 1x1 note slot, accepting only this model's manual.
            note.mayInventoryAddItemFunc = (item, _) => item.identifier == manualId && item.unitCount == 1;
            return note;
        }

        internal static void Bind(GameItem machine, PixelWindow window, GameSlotInventory slot, string manualId) =>
            window.openCallback += () => IssueOnce(machine, slot, manualId);

        private static void IssueOnce(GameItem machine, GameSlotInventory slot, string manualId)
        {
            // First player-owned open happens after saved child nodes are restored. Appending the slot
            // preserves every earlier save graph index. Do not respawn a removed manual or fill a seller's copy.
            // SaveManager persists the base state. With skipValidate=true IsTag() may still read the old
            // modifiedState after the manual was taken; use the authoritative issued marker here.
            if (!GeneralHelper.IsItemOwned(machine) || machine.state.IsTag(IssuedTag)) return;
            if (slot.childItem != null)
            {
                if (slot.childItem.identifier == manualId) machine.EnableTag(IssuedTag, skipValidate: true);
                return;
            }
            var note = ModHelper.SpawnItem(manualId);
            if (note == null || note.identifier != manualId) return;
            GeneralHelper.SetItemOwned(note, true);
            if (!GraphUtils.TryAcceptAllOrDestroy(slot, note, "braindance machine manual")) return;
            if (ReferenceEquals(slot.childItem, note)) machine.EnableTag(IssuedTag, skipValidate: true);
        }

        private static GameItem Create(string id, string titleKey, string hintKey)
        {
            var manual = ItemDirectory.CreateEmptyItem(id);
            manual.SetSpriteAndShape("Items/items_tool", "postit");
            manual.SetGameItemType(TypeHelper.DOCUMENT);
            manual.EnableTag("MACHINE_MANUAL_TAG");
            manual.EnableTag(GeneralHelper.IMPORTANT_TAG);
            manual.SetValue(0);
            manual.unitBaseValue = 0;
            manual.SetUnitCount(1);
            manual.mayStackItemFunc = (_, __) => false;
            manual.maxSlotAmountItemFunc = (_, __, ___) => 1;
            BookHelper.InitPaperGuide(manual);
            void Labels(GameItem item)
            {
                item.name = ExpansionMod.L(titleKey);
                item.shortDescription = ExpansionMod.L(hintKey);
                item.flavorText = id == CutterId ? "" : ModuleImpact(id);
                if (id == EditorId)
                    item.flavorText = "[" + ExpansionMod.L("advanced_compute_module") + "]\n" +
                        ExpansionMod.L("bd_machine_editor_manual_upgrades") + "\n\n" + item.flavorText;
            }
            Labels(manual);
            manual.onLoaded += Labels;
            // Like the native hydroponic note, the editor instructions live entirely in the tooltip.
            if (id == EditorId) return manual;
            manual.mayActivateSlotItemFunc = (item, _, __) => CanRead(item);
            manual.canActivateSlotItemFunc = (item, _, __) => CanRead(item);
            manual.onActivateSlotItemFunc = (item, _, __) =>
            {
                if (CanRead(item)) Open(id, titleKey, hintKey);
            };
            return manual;
        }

        private static bool CanRead(GameItem item) => GeneralHelper.IsItemOwned(item) && HealthData.CanRead();

        private static void Open(string id, string titleKey, string bodyKey)
        {
            try
            {
                Close();
                string title = ExpansionMod.L(titleKey);
                var data = new PaperBookData
                {
                    id = id, title = title, background = ExpansionMod.Id + ":bd-machine-manual-page",
                    width = Width, height = Height, designWidth = Width, designHeight = Height, zoomable = false
                };
                var page = new PaperPageData { name = id };
                data.pages.Add(page);
                var wildPaper = PaperUIManager.Instance?.JoeWildBusinessCard;
                var closeSprite = wildPaper?.transform.Find("CloseButton")?.GetComponent<UnityEngine.UI.Image>()?.sprite;
                data.chrome.Add(new PaperElementData
                {
                    type = "button", id = CloseButton, action = "close", x = Width - 48, y = 15, w = 28, h = 30
                });
                page.elements.Add(new PaperElementData
                {
                    type = "text", id = "bd-manual-close-fallback", text = "×", x = Width - 48, y = 15, w = 28, h = 30,
                    style = "body", fontSize = 26, color = "#272D32", align = "center", valign = "middle", raycast = false
                });
                AddText(page, "title", title, 25, 20, Width - 88, 37, 25, "#262F32");
                // Vanilla Hydroponic Instruction: operation paragraph, then [Module Impact] and three rows.
                AddText(page, "instructions", ExpansionMod.L(bodyKey), 25, id == CutterId ? 61 : 71, Width - 50, 108, 19, "#2A3032");
                if (id == CutterId)
                {
                    AddText(page, "power", ExpansionMod.L("bd_machine_cutter_power"), 25, 197, 440, 84, 19, "#304A40");
                }
                else
                {
                    AddText(page, "module-impact", ExpansionMod.L("bd_machine_manual_impact"), 25, 184, Width - 50, 27, 20, "#304A40");
                    AddText(page, "efficiency", ExpansionMod.L("bd_machine_manual_efficiency"), 36, 216, Width - 65, 25, 18, "#2A3032");
                    AddText(page, "performance", ExpansionMod.L("bd_machine_manual_performance", (id == PrinterId ? ShellPrinter.PerformanceWeight : Balance.PerformanceWeight) / 100m), 36, 244, Width - 65, 25, 18, "#2A3032");
                    AddText(page, "quality", ExpansionMod.L("bd_machine_manual_quality", (id == PrinterId ? ShellPrinter.QualityWeight : Balance.QualityWeight) / 100m), 36, 272, Width - 65, 25, 18, "#2A3032");
                }
                var paper = PaperUI.FromData(ExpansionMod.Id + ":" + id, data, ExpansionMod.Id);
                void StylePage(PaperUI screen)
                {
                    if (id == CutterId)
                    {
                        // Native paper text otherwise overflows the heading and power sections.
                        var heading = screen.Get("title")?.text;
                        if (heading != null)
                        {
                            heading.enableWordWrapping = false;
                            heading.fontSizeMin = 17;
                            heading.fontSizeMax = 25;
                            heading.enableAutoSizing = true;
                        }
                        var instructions = screen.Get("instructions")?.text;
                        if (instructions != null)
                        {
                            instructions.fontSizeMin = 15;
                            instructions.fontSizeMax = 19;
                            instructions.enableAutoSizing = true;
                        }
                    }
                    var image = screen.Get(CloseButton)?.image;
                    if (image == null) return;
                    if (closeSprite != null)
                    {
                        image.sprite = closeSprite;
                        image.color = Color.white;
                    }
                    else
                    {
                        image.canvasRenderer.cullTransparentMesh = false;
                        image.color = Color.clear;
                    }
                }
                paper.Rebuilt += StylePage;
                openManual = paper;
                paper.Show();
                StylePage(paper);
            }
            catch (Exception e)
            {
                Close();
                log?.Warning("Braindance machine manual unavailable: " + e.GetType().Name);
            }
        }

        private static string ModuleImpact(string id) =>
            ExpansionMod.L("bd_machine_manual_impact") + "\n  " + ExpansionMod.L("bd_machine_manual_efficiency") +
            "\n  " + ExpansionMod.L("bd_machine_manual_performance", (id == PrinterId ? ShellPrinter.PerformanceWeight : Balance.PerformanceWeight) / 100m) + "\n  " + ExpansionMod.L("bd_machine_manual_quality", (id == PrinterId ? ShellPrinter.QualityWeight : Balance.QualityWeight) / 100m);

        private static void AddText(PaperPageData page, string id, string text, int x, int y, int w, int h, int size, string color) =>
            page.elements.Add(new PaperElementData
            {
                type = "text", id = id, text = text, x = x, y = y, w = w, h = h,
                fontSize = size, color = color, style = "body", align = "left", valign = "top", wrap = true, raycast = false
            });

        private static void Close()
        {
            var paper = openManual;
            openManual = null;
            paper?.Close();
        }
    }
}
