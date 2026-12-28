using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;

namespace BraindanceExpansion
{
    [HarmonyPatch(typeof(SaveManager), "DecodeNodesInternal")]
    internal static class BraindanceStorageLoad
    {
        [ThreadStatic] internal static bool LegacyLayout;

        // The native loader constructs the item before restoring tags/shape, then reattaches its
        // contents at exact saved coordinates. Select a correctly sized grid at construction.
        private static GameItem CreateSavedItem(string id, bool fallback, SaveItemNode node)
        {
            if (id == "slip" && node?.itemState?.IsTag(ExpansionMod.UpdateNoteTag) == true)
            {
                var note = DirectoryMaster.Item(id, fallback);
                note.onLoaded += ExpansionMod.LocalizeUpdateNote;
                return note;
            }
            if (id != BraindanceStorage.Id || node == null || id != node.identifier) return DirectoryMaster.Item(id, fallback);
            var savedShape = node.itemShape?.Build();
            bool prior = LegacyLayout;
            LegacyLayout = savedShape == null || savedShape.width == 3 && savedShape.height == 2;
            try { return DirectoryMaster.Item(id, fallback); }
            finally { LegacyLayout = prior; }
        }

        // The new native module bay is always storage #1. Older test saves used
        // #1 for input and #2 for output. Remap only old printer nodes during
        // decode; restore the caller's serialized objects even on an exception.
        internal static List<int>? PrinterModuleIndices(SaveItemNode node)
        {
            if(node.identifier!=ShellPrinter.Id||node.itemState?.IsTag(MachineHelper.STANDARD_MACHINE_TAG)==true||
                node.childItemInventoryNode==null)return null;
            return node.childItemInventoryNode.Select(i=>i==1?2:i==2?3:i).ToList();
        }
        private static void Prefix(List<SaveItemNode> __0,out List<(SaveItemNode node,List<int> original)> __state)
        {
            __state=new List<(SaveItemNode,List<int>)>();
            if(__0==null)return;
            foreach(var node in __0)
            {
                var migrated=PrinterModuleIndices(node);
                if(migrated==null)continue;
                __state.Add((node,node.childItemInventoryNode));
                node.childItemInventoryNode=migrated;
            }
        }
        private static void Finalizer(List<(SaveItemNode node,List<int> original)> __state)
        {
            if(__state==null)return;
            foreach(var entry in __state)entry.node.childItemInventoryNode=entry.original;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var target = AccessTools.Method(typeof(DirectoryMaster), nameof(DirectoryMaster.Item),
                new[] { typeof(string), typeof(bool) });
            var factory = AccessTools.Method(typeof(BraindanceStorageLoad), nameof(CreateSavedItem));
            var code = instructions.ToList();
            var identifier = AccessTools.Field(typeof(SaveItemNode), nameof(SaveItemNode.identifier));
            int call = target == null || factory == null || identifier == null
                ? -1 : code.FindIndex(i => i.Calls(target));
            // Reuse the exact node load feeding SaveItemNode.identifier. Leave its
            // original field read and all incoming branches at the call site intact.
            if (call < 3 || code.FindLastIndex(i => i.Calls(target)) != call ||
                !LoadsLocal(code[call - 3].opcode) || code[call - 2].opcode != OpCodes.Ldfld ||
                !Equals(code[call - 2].operand, identifier) || code[call - 1].opcode != OpCodes.Ldc_I4_1 ||
                code.Skip(call - 2).Take(3).Any(i => i.blocks.Count != 0))
            {
                LayoutAvailable = false;
                Log?.Warning("Unrecognized item decoder. Legacy case layout disabled. Keep the original save.");
                return code;
            }
            var load = code[call - 3];
            code[call] = new CodeInstruction(code[call]) { opcode = load.opcode, operand = load.operand };
            code.Insert(call + 1, new CodeInstruction(OpCodes.Call, factory));
            LayoutAvailable = true;
            return code;
        }

        private static bool LayoutAvailable;
        internal static ModLog? Log;
        internal static void CheckLayout(ModLog? log)
        {
            Log = log;
            if (!LayoutAvailable) log?.Warning("Legacy storage layout unavailable. Keep a copy of older saves.");
        }

        private static bool LoadsLocal(OpCode op) => op == OpCodes.Ldloc || op == OpCodes.Ldloc_S ||
            op == OpCodes.Ldloc_0 || op == OpCodes.Ldloc_1 || op == OpCodes.Ldloc_2 || op == OpCodes.Ldloc_3;
    }

    // Skip retired or mismatched paths during decode. After shape restore the item
    // callback rebinds its legacy-sized or current artwork without changing the grid.
    [HarmonyPatch(typeof(SaveManager), "IsRetiredItemSprite")]
    internal static class BraindanceRetiredSprites
    {
        internal static bool IsRetired(string id, string sprite) =>
            id == ExpansionMod.MachineId && (sprite == "copier-b" || sprite == "legacy-duplicator") ||
            id == ExpansionMod.OvernightEditorId && (sprite == "cutting-editor-e" || sprite == "editor-placeholder") ||
            id == BuybackRules.SignId && sprite == "bdd-buyback-sign" ||
            id == BraindanceStorage.Id && sprite == "bd-storage-case" ||
            sprite == "edit-chip-placeholder" && id != null && EditorCommerceRules.TryGetChip(id, out _) ||
            (id == PlayerCatalog.BasicId || id == PlayerCatalog.CarbonId || id == PlayerCatalog.LimitedId) && sprite == "player-placeholder" ||
            (id == ExpansionMod.MasterId || id == ExpansionMod.CarrierId) && (IsOldTapeSprite(sprite) || ShellArt.IsGenerated(sprite));

        private static bool IsOldTapeSprite(string sprite) => sprite switch
        {
            "chip-b" => true,
            "chip-b-black-red" => true,
            "chip-b-gray-blank" => true,
            "chip-b-raw-master" => true,
            "chip-b-theme-action" => true,
            "chip-b-theme-dream" => true,
            "chip-b-theme-life" => true,
            "chip-b-theme-social" => true,
            "chip-b-theme-tech" => true,
            "legacy-carrier" => true,
            "legacy-finished-placeholder" => true,
            "legacy-master" => true,
            _ => false
        };

        private static void Postfix(SaveItemNode __0, ref bool __result)
        {
            if (!__result && __0 != null && IsRetired(__0.identifier, __0.spritePath)) __result = true;
        }
    }

}
