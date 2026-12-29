using System.Reflection;
using System.Runtime.CompilerServices;

internal static class EditorChipInventoryChecks
{
    internal static void Run(Assembly native, Assembly mod, Func<string, bool, object> item, Func<int, object> grid,
        Action<object, object> attach, Func<object?, object> slot, Action<object, string, object?> set,
        Action<object, string, object> tag, Action<bool, string> check)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type N(string name) => native.GetType(name, true)!;
        Type M(string name) => mod.GetType("BraindanceExpansion." + name, true)!;
        object? Read(object x, string name) => x.GetType().GetProperty(name, flags)!.GetValue(x);
        Array Typed(Type type, params object[] values)
        {
            var result = Array.CreateInstance(type, values.Length);
            for (int i = 0; i < values.Length; i++) result.SetValue(values[i], i);
            return result;
        }

        const string clean = "braindance_edit_chip_test", rental = "braindance_rental_chip";
        var shop = RuntimeHelpers.GetUninitializedObject(N("EmporiumEntry"));
        var current = N("EmporiumEntry").GetField("<Instance>k__BackingField", flags)!;
        var previous = current.GetValue(null);
        var stock = grid(6);
        set(shop, "<invElement>k__BackingField", stock);
        object Stock(string id, bool owned = true)
        {
            var chip = item(id, owned);
            var shape = Activator.CreateInstance(N("GridShapeBuilder"), 1, 1)!;
            shape.GetType().GetMethod("SetDataFill", new[] { typeof(byte) })!.Invoke(shape, new object[] { (byte)1 });
            var built = shape.GetType().GetMethod("Build")!.Invoke(shape, null);
            set(chip, "shape", built);
            set(chip, "modifiedShape", built);
            attach(stock, chip);
            return chip;
        }

        var machine = item("braindance_editor", true);
        var resident = item("braindance_mosaic_chip_test", true);
        var a = slot(null);
        var b = slot(resident);
        var c = slot(null);
        set(resident, "parentInventory", b);
        var slots = Typed(N("GameSlotInventory"), a, b, c);
        var editor = RuntimeHelpers.GetUninitializedObject(M("OvernightEditor"));
        set(editor, "machine", machine);
        set(editor, "editChipSlot", a);
        set(editor, "chipSlots", slots);
        M("OvernightEditor").GetMethod("BindTurbo", flags)!.Invoke(null, new[] { editor });
        var type = M("EditorChipInventory");
        // Model all three upgraded slots, including the native transfer of a displaced chip.
        var checking = type.GetMethod("Checking", flags)!;
        foreach (var input in new[] { a, b, c })
            set(input, "mayInventoryRemoveItemFunc", (Func<object,object,bool>)((chip, _) =>
                (bool)checking.Invoke(null, new[] { chip })!));
        object[] Available() => (object[])type.GetMethod("Available", flags)!.Invoke(null, new[] { machine })!;
        bool Install(object[] chips, string[] edits, Func<bool> commit) =>
            (bool)type.GetMethod("TryInstall", flags)!.Invoke(null, new object[] { machine, slots, Typed(N("GameItem"), chips),
                Typed(M("EditKind"), edits.Select(name => Enum.Parse(M("EditKind"), name)).ToArray()), commit })!;

        try
        {
            current.SetValue(null, shop);
            var denoise = Stock(clean);
            var programmer = Stock("braindance_programmable_edit_chip");
            tag(programmer, "braindance_expansion.edit_memory_v1", clean + ";" + rental);
            tag(programmer, "braindance_expansion.edit_active_v1", rental);
            var locked = Stock(clean);
            tag(locked, "LOCKED_TAG", true);
            Stock("braindance_rough_cut_chip");
            Stock("braindance_programmable_edit_chip");
            Stock(clean, false);
            check(Available().SequenceEqual(new[] { resident, denoise, programmer }) &&
                (int)Read(denoise, "uniqueId")! == 0, "editor lists installed first, active programs once and only removable stock without allocating IDs");

            set(stock, "overrideLockRemove", true);
            check(Available().SequenceEqual(new[] { resident }), "sealed stock cannot supply editor chips");
            set(stock, "overrideLockRemove", false);
            var selected = new[] { denoise, programmer };
            var edits = new[] { "Denoise", "Rental" };
            object?[] Position(object chip) => new[] { "minX", "minY", "orientation", "flipped" }
                .Select(name => Read(Read(chip, "modifiedShape")!, name)).ToArray();
            var original = Position(denoise);
            var programOrigin = Position(programmer);
            bool Restored() => Read(denoise, "parentInventory") == stock && Read(programmer, "parentInventory") == stock &&
                Position(denoise).SequenceEqual(original) && Position(programmer).SequenceEqual(programOrigin) && Read(a, "childItem") == null &&
                Read(b, "childItem") == resident && Read(c, "childItem") == null;
            check(!Install(new[] { denoise, denoise }, new[] { "Denoise", "Denoise" }, () => true) && Restored(),
                "repeated editor selection cannot duplicate a physical chip");
            set(c, "overrideLockInsert", true);
            tag(resident, "LOCKED_TAG", true);
            check(!Install(selected, edits, () => true) && Restored(), "insufficient free slots preserve chip origins");
            tag(resident, "LOCKED_TAG", false);
            set(c, "overrideLockInsert", false);
            set(a, "onSlotAddItemEndFunc", (Action<object, object, object>)((_, _, _) =>
                tag(programmer, "braindance_expansion.edit_active_v1", clean)));
            check(!Install(selected, edits, () => true) && Restored(), "a changed second program during transfer rolls the first chip back");
            set(a, "onSlotAddItemEndFunc", null);
            tag(programmer, "braindance_expansion.edit_active_v1", rental);
            set(stock, "onSlotRemoveItemEndFunc", (Action<object, object, object>)((chip, _, _) =>
            {
                if (chip == programmer) throw new InvalidOperationException("detached");
            }));
            check(!Install(selected, edits, () => true) && Restored(), "a throwing source callback recovers even the already detached chip");
            set(stock, "onSlotRemoveItemEndFunc", null);
            set(c, "onSlotAddItemEndFunc", (Action<object, object, object>)((_, _, _) =>
                throw new InvalidOperationException("attached")));
            check(!Install(selected, edits, () => true) && Restored(), "a throwing destination callback recovers both attached chips");
            set(c, "onSlotAddItemEndFunc", null);
            check(!Install(selected, edits, () => false) && Restored(), "declined editor job restores both chips without moving a resident");
            check(Install(selected, edits, () => true) && Read(a, "childItem") == denoise &&
                Read(b, "childItem") == resident && Read(c, "childItem") == programmer &&
                Available().Length == 3, "editor moves the exact reusable chips into non-contiguous free slots");
            var replacement = Stock("braindance_stabilization_chip");
            var changed = new[] { denoise, resident, replacement };
            var changedEdits = new[] { "Denoise", "Mosaic", "Stabilization" };
            bool Fits() => (bool)type.GetMethod("CanFit", flags)!.Invoke(null, new object[] { machine, Typed(N("GameItem"), changed) })!;
            bool Unchanged() => Read(a, "childItem") == denoise && Read(b, "childItem") == resident &&
                Read(c, "childItem") == programmer && Read(replacement, "parentInventory") == stock;
            set(stock, "overrideLockInsert", true);
            check(Available().Contains(replacement) && !Fits() && !Install(changed, changedEdits, () => true) && Unchanged(),
                "full editor lists stock but preserves the old selection without a safe return cell");
            set(stock, "overrideLockInsert", false);
            check(Fits() && !Install(changed, changedEdits, () => false) && Unchanged(),
                "rejected replacement restores both the incoming and the displaced chip");
            check(Install(changed, changedEdits, () => true) && Read(c, "childItem") == replacement &&
                Read(programmer, "parentInventory") == stock && Available().Distinct().Count() == 4,
                "a full editor returns only the displaced reusable chip to stock");
        }
        finally { current.SetValue(null, previous); }
    }
}
