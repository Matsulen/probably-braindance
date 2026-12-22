using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal sealed class PlayerProduct
    {
        internal PlayerProduct(string id, string model, string title, string description, int price, string spriteKey, bool luxury = false)
        {
            Id = id;
            Model = model;
            TitleKey = title;
            DescriptionKey = description;
            DefaultPrice = price;
            IsLuxury = luxury;
            SpriteKey = spriteKey;
        }

        internal string Id { get; }
        internal string Model { get; }
        internal string TitleKey { get; }
        internal string DescriptionKey { get; }
        private int DefaultPrice { get; }
        internal int BasePrice => Id switch
        {
            PlayerCatalog.BasicId => Balance.Int("players.bdd_100_price", DefaultPrice, 0, 1000000, "BDD-100 播放器基础价格（信用点）"),
            PlayerCatalog.CarbonId => Balance.Int("players.bdd_3007x_price", DefaultPrice, 0, 1000000, "BDD-3007X 播放器基础价格（信用点）"),
            _ => Balance.Int("players.bdd_lx_price", DefaultPrice, 0, 1000000, "BDD-LX 限定版播放器基础价格（信用点）")
        };
        internal bool IsLuxury { get; }
        internal string SpriteKey { get; }
    }

    internal static class PlayerCatalog
    {
        // The registered IDs are stable even when the approved product sprites replace the placeholder.
        internal const string BasicId = "braindance_player_bdd_100";
        internal const string CarbonId = "braindance_player_bdd_3007x";
        internal const string LimitedId = "braindance_player_bdd_lx";
        internal const int Width = 3;
        internal const int Height = 2;
        
        internal const string LegacyFootprintSprite = "player-placeholder";
        internal const string BasicApprovedSprite = "bdd-100-metal-b";
        internal const string CarbonApprovedSprite = "bdd-3007x-metal-b-e";
        internal const string LimitedApprovedSprite = "bdd-lx-metal-b-e";

        internal static string SpriteForFootprint(PlayerProduct product, bool isNewFootprint) =>
            isNewFootprint ? product.SpriteKey : LegacyFootprintSprite;

        internal static IReadOnlyList<PlayerProduct> All { get; } = Array.AsReadOnly(new[]
        {
            new PlayerProduct(BasicId, "BDD-100", "bdd_100_name", "bdd_100_desc", 100, spriteKey: BasicApprovedSprite),
            new PlayerProduct(CarbonId, "BDD-3007X", "bdd_3007x_name", "bdd_3007x_desc", 250, spriteKey: CarbonApprovedSprite),
            new PlayerProduct(LimitedId, "BDD-LX", "bdd_lx_name", "bdd_lx_desc", 1200, luxury: true, spriteKey: LimitedApprovedSprite)
        });
    }
}



