using System;
using System.Collections.Generic;
using UnityEngine;

namespace BraindanceExpansion
{
    internal static class BiancaRewards
    {
        internal const string ChipId = EditorCommerceRules.BiancaChipId;
        private const string NativeCore = "system_uncapped_neural_core";
        private const string TapeMark = "braindance_expansion.bianca_original";
        private const string TapeSprite = "bd-bianca-tape-01";
        private const string ActorAlias = "braindance_expansion.bianca.actor.portrait";
        private const string ActorFallback = "augBMMale3";
        private static readonly PortraitBinding[] Actors = {
            new PortraitBinding("bd-bianca-attendant", ActorAlias, ActorFallback),
            new PortraitBinding("bd-bianca-bamboo", ActorAlias + ".bamboo", ActorFallback),
            new PortraitBinding("bd-bianca-gala", ActorAlias + ".gala", ActorFallback),
            new PortraitBinding("bd-bianca-traveller", ActorAlias + ".traveller", ActorFallback)
        };
        private static readonly PortraitBinding Company = new PortraitBinding("bd-bianca-betterfeel-a",
            "braindance_expansion.bianca.contact.portrait", "femaleUpper1");

        // Registry previews use the original. Only a scheduled visit draws an outfit.
        internal static string ActorSprite(bool visit)
        {
            int first = visit ? RNG.GetRandomInt(0, Actors.Length - 1) : 0;
            for (int i = 0; i < Actors.Length; ++i)
            {
                string key = Actors[(first + i) % Actors.Length].SpriteKey();
                if (key != ActorFallback) return key;
            }
            return ActorFallback;
        }
        internal static string CorpSprite => Company.SpriteKey();
        internal static void Enable() => ModHook.OnModAssetsLoaded += AssetsLoaded;
        internal static void Disable()
        {
            ModHook.OnModAssetsLoaded -= AssetsLoaded;
            foreach (var actor in Actors) actor.Clear();
            Company.Clear();
        }
        private static void AssetsLoaded(LoadedMod mod)
        {
            if (mod.Manifest.ID != ExpansionMod.Id) return;
            foreach (var actor in Actors) actor.Load(mod);
            Company.Load(mod);
        }

        internal sealed class PortraitBinding
        {
            private readonly string asset, alias, fallback;
            private Texture2D? texture;
            private Sprite? sprite;
            private Dictionary<string, Sprite>? owner;

            internal PortraitBinding(string asset, string alias, string fallback)
            { this.asset = asset; this.alias = alias; this.fallback = fallback; }

            private void Unregister()
            {
                if (owner != null && owner.TryGetValue(alias, out var existing) && ReferenceEquals(existing, sprite))
                    owner.Remove(alias);
                owner = null;
            }
            internal void Clear()
            {
                Unregister();
                if (sprite != null) UnityEngine.Object.Destroy(sprite);
                sprite = null;
                texture = null;
            }
            internal void Load(LoadedMod mod)
            {
                if (!mod.Textures.TryGetValue(asset, out var next) || next == null ||
                    next.width != 288 || next.height != 211 || ReferenceEquals(texture, next)) return;
                Clear();
                texture = next;
            }
            internal string SpriteKey()
            {
                var registry = SpriteDict.Instance?.spriteDictionary;
                if (texture == null || registry == null) return fallback;
                if (registry.TryGetValue(alias, out var existing))
                    return ReferenceEquals(existing, sprite) ? alias : fallback;
                if (!registry.TryGetValue(fallback, out var sample) || sample == null)
                    registry.TryGetValue("maleScav3", out sample);
                if (sample == null || sample.rect.width <= 0f || sample.rect.height <= 0f) return fallback;
                if (sprite == null)
                {
                    texture.filterMode = FilterMode.Point;
                    texture.wrapMode = TextureWrapMode.Clamp;
                    sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                        new Vector2(sample.pivot.x / sample.rect.width, sample.pivot.y / sample.rect.height),
                        sample.pixelsPerUnit, 0, SpriteMeshType.FullRect);
                    if (sprite == null) return fallback;
                    sprite.name = alias;
                }
                if (!ReferenceEquals(owner, registry)) Unregister();
                registry.Add(alias, sprite);
                owner = registry;
                return alias;
            }
        }

        private const string ExtraIds = "single-pov,celebrity-recording,high-picture-quality,clear-audio,well-known";
        private static readonly EditKind[] Edits = { EditKind.Stabilization, EditKind.Dolby, EditKind.PremiumEdit };

        internal static GameItem? MakeTape(string themeId, Guid rewardId)
        {
            var theme = ConfirmedThemeCatalog.Find(themeId);
            if (theme == null || !theme.LegalOrdinary) return null;
            // Start with a clean recorded master so the native editor can apply all three edits.
            Tape? tape = Tape.FromRecordedSupplier(theme.CreateRaw(rewardId, Balance.Int("bianca.reward_complexity", 4, 1, 10, "比安卡成片保留的旧版等级；正式题材与词条覆盖该等级，不用该值决定时长。"),
                theme.SampleBase((int)((uint)rewardId.GetHashCode() % (uint)theme.SamplingCount)), ExtraIds), Guid.NewGuid());
            foreach (var edit in Edits) tape = Tape.Edit(tape, edit, Guid.NewGuid());
            if (tape == null) return null;
            var item = ModHelper.SpawnItem(ExpansionMod.MasterId);
            if (item == null) return null;
            item.EnableTag(TapeMark);
            ExpansionMod.WriteTape(item, tape);
            Apply(item, tape);
            return item;
        }

        // Persistent tag belongs to the hand-delivered original, not subsequent duplicates.
        internal static void Apply(GameItem item, Tape tape)
        {
            if (tape.Role != TapeRole.Finished || !item.IsTag(TapeMark)) return;
            item.name = ExpansionMod.L("bianca_tape_name");
            if (ShellArt.Read(item).Empty && InventoryArt.HasFullFootprint(item, SpriteKeys.TapeWidth, SpriteKeys.TapeHeight))
                item.SetSpriteQuick(ExpansionMod.Id, TapeSprite);
        }

        internal static GameItem? MakeChip() => ModHelper.SpawnItem(ChipId);
        internal static GameItem? MakeCore() => DirectoryMaster.Item(NativeCore, true);
    }
}
