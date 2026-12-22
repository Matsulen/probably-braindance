namespace BraindanceExpansion
{
    internal static class BraindanceMachinePower
    {
        internal static bool CanPower(GameItem machine, GameSlotInventory battery) =>
            ExpansionMod.Single(battery) is GameItem cell && GeneralHelper.IsItemOwned(cell) &&
            MachineHelper.CanPower(machine, battery);

        internal static void Restore(GameItem machine, GameInventory modules, int basePower)
        {
            // PlayerStore has already restored the machine lock and attached its modules.
            // ApplyModifiedPower handles ship systems. Use the native machine calculation
            // without OnMachineActioned's durability cost, then let Refresh sync our speed.
            machine.ModifyTag("MACHINERY_DRAWN_POWER_BASE", tag => tag.SetInt(basePower), skipValidate: false);
            ModuleHelper.ApplyBasicModuleEffect(modules, null, machine);
        }
    }
}
