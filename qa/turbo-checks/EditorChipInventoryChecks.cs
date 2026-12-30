using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class EditorChipInventoryChecks
{
    internal static void Run(Assembly native, Assembly mod, Func<string, bool, object> item, Func<int, object> grid,
        Action<object, object> attach, Func<object?, object> slot, Action<object, string, object?> set,
        Action<object, string, object> tag, Action<bool, string> check, Func<object, object> reload)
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
        const string memory = "braindance_expansion.edit_memory_v1", active = "braindance_expansion.edit_active_v1";
        string ProgramOf(object chip) => (string)N("GameItem").GetMethod("ReadTagString", flags)!.Invoke(chip, new[] { active })!;
        var shop = RuntimeHelpers.GetUninitializedObject(N("EmporiumEntry"));
        var current = N("EmporiumEntry").GetField("<Instance>k__BackingField", flags)!;
        var previous = current.GetValue(null);
        var stock = grid(10);
        set(shop, "<invElement>k__BackingField", stock);
        object Piece(string id, bool owned = true, int width = 1)
        {
            var chip = item(id, owned);
            var shape = Activator.CreateInstance(N("GridShapeBuilder"), width, 1)!;
            shape.GetType().GetMethod("SetDataFill", new[] { typeof(byte) })!.Invoke(shape, new object[] { (byte)1 });
            var built = shape.GetType().GetMethod("Build")!.Invoke(shape, null);
            set(chip, "shape", built);
            set(chip, "modifiedShape", built);
            return chip;
        }
        object Stock(string id, bool owned = true)
        {
            var chip = Piece(id, owned);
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

        object[] Available() => (object[])type.GetMethod("Available", flags)!.Invoke(null, new[] { machine })!;
        bool noRoom = false;
        bool Install(object[] chips, string[] edits, Func<bool> commit)
        {
            var args = new object[] { machine, slots, Typed(N("GameItem"), chips),
                Typed(M("EditKind"), edits.Select(name => Enum.Parse(M("EditKind"), name)).ToArray()), commit, false };
            bool ok = (bool)type.GetMethod("TryInstall", flags)!.Invoke(null, args)!;
            noRoom = (bool)args[5];
            return ok;
        }

        try
        {
            current.SetValue(null, shop);
            var denoise = Stock(clean);
            var programmer = Stock("braindance_programmable_edit_chip");
            tag(programmer, memory, clean + ";" + rental);
            tag(programmer, active, rental);
            var locked = Stock(clean);
            tag(locked, "LOCKED_TAG", true);
            Stock("braindance_rough_cut_chip");
            var idle = Stock("braindance_programmable_edit_chip");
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
            check(!Install(new[] { programmer, programmer }, edits, () => true) && Restored() && ProgramOf(programmer) == rental,
                "a single physical chip cannot run two different learned programs in one job");
            set(c, "overrideLockInsert", true);
            tag(resident, "LOCKED_TAG", true);
            check(!Install(selected, edits, () => true) && Restored(), "insufficient free slots preserve chip origins");
            tag(resident, "LOCKED_TAG", false);
            set(c, "overrideLockInsert", false);
            set(a, "onSlotAddItemEndFunc", (Action<object, object, object>)((_, _, _) =>
                tag(programmer, active, clean)));
            check(!Install(selected, edits, () => true) && Restored() && ProgramOf(programmer) == rental,
                "a program change during transfer rolls back the chip and its previous program");
            set(a, "onSlotAddItemEndFunc", null);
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
            bool Fits(object[] selection) => (bool)type.GetMethod("CanFit", flags)!.Invoke(null, new object[] { machine, Typed(N("GameItem"), selection) })!;
            bool Unchanged() => Read(a, "childItem") == denoise && Read(b, "childItem") == resident &&
                Read(c, "childItem") == programmer && Read(replacement, "parentInventory") == stock;
            set(stock, "overrideLockInsert", true);
            check(Available().Contains(replacement) && !Fits(changed) && !Install(changed, changedEdits, () => true) && Unchanged(),
                "full editor lists stock but preserves the old selection without a safe return cell");
            check(!Install(new[] { programmer, resident, replacement }, new[] { "Denoise", "Mosaic", "Stabilization" }, () => true) &&
                Unchanged() && ProgramOf(programmer) == rental, "a full return inventory prevents a partial program switch");
            set(stock, "overrideLockInsert", false);
            check(Fits(changed) && !Install(changed, changedEdits, () => false) && Unchanged(),
                "rejected replacement restores both the incoming and the displaced chip");
            check(Install(changed, changedEdits, () => true) && Read(c, "childItem") == replacement &&
                Read(programmer, "parentInventory") == stock && Position(programmer).SequenceEqual(programOrigin) &&
                Available().Distinct().Count() == 4,
                "a full editor returns only the displaced reusable chip to stock");
            tag(idle, memory, clean + ";" + rental);
            tag(idle, active, clean);
            check((bool)M("ProgrammableEditChip").GetMethod("Delete", flags)!.Invoke(null, new[] { idle, clean })! &&
                Available().Contains(idle) && ProgramOf(idle) == "", "deleting the active program leaves the other program available but inactive");
            var mixed = new[] { programmer, resident, idle };
            var mixedEdits = new[] { "Denoise", "Mosaic", "Rental" };
            bool bothSwitched = false;
            check(!Install(mixed, mixedEdits, () =>
            {
                bothSwitched = ProgramOf(programmer) == clean && ProgramOf(idle) == rental;
                throw new InvalidOperationException("commit failed");
            }) && bothSwitched && ProgramOf(programmer) == rental && ProgramOf(idle) == "" &&
                Read(programmer, "parentInventory") == stock && Read(idle, "parentInventory") == stock &&
                Read(a, "childItem") == denoise && Read(b, "childItem") == resident && Read(c, "childItem") == replacement,
                "a throwing commit restores active and idle programs, stock and all displaced chips");
            check(Install(mixed, mixedEdits, () => true) && ProgramOf(programmer) == clean && ProgramOf(idle) == rental,
                "two physical programmers can run distinct programs, including one with an idle selection");

            // Two identical cases. A rotated 3-cell chip belongs to the second, away from the first free cell.
            object Case(object box)
            {
                var inner = grid(5);
                var window = RuntimeHelpers.GetUninitializedObject(N("PixelWindow"));
                var parents = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("GameItem")))!;
                parents.Add(box);
                set(window, "<parentItems>k__BackingField", parents);
                set(window, "<childElement>k__BackingField", inner);
                N("GameInventory").GetField("<parent>k__BackingField", flags)!.SetValue(inner, window);
                set(box, "contentWindow", window);
                return inner;
            }
            IList Items(object bag) => (IList)N("GameGridInventory").GetField("items", flags)!.GetValue(bag)!;
            set(shop, "<backInvinvElement>k__BackingField", grid(5));
            var other = Stock("braindance_storage_case");
            var box = Stock("braindance_storage_case");
            set(other, "uniqueId", 301);
            var decoy = Case(other);
            var inside = Case(box);
            void Place(object part, int x, int y, bool rotate = false)
            {
                N("GridShapeBuilder").GetMethods(flags).Single(m => m.Name == "SetTransform" && m.GetParameters().Length == 4)
                    .Invoke(Read(part, "modifiedShape"), new object[] { x, y, rotate, rotate ? 1 : 0 });
                set(part, "parentInventory", inside);
                Items(inside).Add(part);
            }
            var boxed = Piece(rental, width: 3);
            set(boxed, "uniqueId", 303);
            Place(boxed, 1, 1, true);
            var origin = Position(boxed);
            var socket = Read(idle, "parentInventory")!;
            bool UseBoxed() => Install(new[] { programmer, resident, boxed }, mixedEdits, () => true);
            check(Available().Contains(boxed) && (int)Read(box, "uniqueId")! == 0 && UseBoxed() &&
                (int)Read(box, "uniqueId")! > 0 && Read(socket, "childItem") == boxed,
                "the editor can select and install from a nested case");

            // Rebuild both objects from native save data without retaining a live container reference.
            Items(stock).Remove(box);
            box = reload(box);
            attach(stock, box);
            inside = Case(box);
            boxed = reload(boxed);
            set(boxed, "parentInventory", socket);
            set(socket, "currentItem", boxed);
            set(inside, "onSlotRemoveItemEndFunc", (Action<object, object, object>)((_, _, _) =>
                throw new InvalidOperationException("rollback after removal")));
            bool attempted = false;
            check(!Install(mixed, mixedEdits, () => { attempted = true; return false; }) && attempted && !noRoom &&
                Read(socket, "childItem") == boxed && Items(inside).Count == 0 && Read(idle, "parentInventory") == stock,
                "a declined update restores the chip and keeps its saved return address");
            set(inside, "onSlotRemoveItemEndFunc", null);
            check(Install(mixed, mixedEdits, () => true) && Read(boxed, "parentInventory") == inside &&
                Items(inside).Count == 1 && Position(boxed).SequenceEqual(origin) && Items(decoy).Count == 0,
                "retry returns the same chip to its saved case, cell, rotation and flip");
            check(UseBoxed(), "a returned chip can be installed again");
            var blocker = Piece(clean);
            var filler = Piece(clean);
            Place(blocker, 1, 2);
            Place(filler, 0, 2);
            check(!Fits(mixed) && !Install(mixed, mixedEdits, () => true) && noRoom && Read(socket, "childItem") == boxed &&
                Read(idle, "parentInventory") == stock && Items(inside).Count == 2 && Items(decoy).Count == 0,
                "a full case cannot redirect a chip to another case or the roomy backpack");
            N("GameGridInventory").GetMethod("Expel", flags)!.Invoke(inside, new[] { filler });
            check(Fits(mixed) && Install(mixed, mixedEdits, () => true) && Read(boxed, "parentInventory") == inside &&
                (int)Position(boxed)[0]! == 0 && Position(boxed).Skip(2).SequenceEqual(origin.Skip(2)) &&
                Items(inside).Contains(blocker) && Items(inside).Count == 2,
                "an occupied home cell uses the free column of that case without displacing its occupant");
            check(UseBoxed(), "a chip can be selected from its new cell");
            check(Install(new[] { blocker, resident, boxed }, mixedEdits, () => true),
                "two installed chips remember separate origins in one case");
            var blockerSlot = Read(blocker, "parentInventory")!;
            for (int y = 0; y < 5; y++)
            {
                Place(Piece(clean), 1, y);
                if (y >= 3) Place(Piece(clean), 0, y);
            }
            // Each chip fits on its own, but both need part of the same last column.
            check(!Install(mixed, mixedEdits, () => true) && noRoom && Items(inside).Count == 7 &&
                Read(blockerSlot, "childItem") == blocker && Read(socket, "childItem") == boxed &&
                Read(programmer, "parentInventory") == stock && Read(idle, "parentInventory") == stock,
                "competing returns signal insufficient space and roll back the entire update");
            Items(stock).Remove(box);
            set(box, "parentInventory", null);
            check(!Fits(mixed) && !Install(mixed, mixedEdits, () => true) && noRoom &&
                Read(socket, "childItem") == boxed && Items(decoy).Count == 0 &&
                Read(idle, "parentInventory") == stock,
                "a missing recorded source refuses replacement instead of moving the chip into unrelated stock");
        }
        finally { current.SetValue(null, previous); }
    }
}
