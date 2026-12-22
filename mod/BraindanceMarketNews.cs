using System;
using System.Collections;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class BraindanceMarketNews
    {
        private sealed class Entry
        {
            internal readonly string Key;
            internal readonly string Id;
            private readonly int percent, days, weight;
            internal int Percent => Balance.Int("market." + Key + ".percent", percent,
                percent < 0 ? -100 : 0, percent < 0 ? 0 : 500,
                "超梦报纸事件：" + Purpose + "的市价涨跌（%）");
            internal int Days => Balance.Int("market." + Key + ".days", days, 1, 365,
                "超梦报纸事件：" + Purpose + "的行情持续时间（天）");
            internal int Weight => Balance.Int("market." + Key + ".weight", weight, 0, 1000,
                "超梦报纸事件：" + Purpose + "的自然出现权重");
            internal int IntelWeight => Balance.Int("market." + Key + ".intel_weight", 60, 0, 1000,
                "情报贩子：" + Purpose + "的情报出现权重");
            private string Purpose => Key == "hit_player" ? "爆款超梦播放器" :
                Key == "hit_tape" ? "热门超梦" : "劣质播放器流通";

            internal Entry(string key, int percent, int days, int weight)
            {
                Key = key;
                Id = ExpansionMod.Id + ".market." + key;
                this.percent = percent;
                this.days = days;
                this.weight = weight;
            }
        }

        private static readonly Entry[] Entries =
        {
            new Entry("hit_player", 25, 2, 10),
            new Entry("hit_tape", 40, 3, 8),
            new Entry("cheap_players", -10, 2, 10)
        };

        private static readonly List<StoreEventBlueprint> Blueprints = new List<StoreEventBlueprint>();
        private static readonly List<Action<StoreClient>> IntelDialogs = new List<Action<StoreClient>>();
        private static IList? marketList, intelList, intelWeights, intelIds;
        private static ModLog? log;

        internal static void Enable(ModLog? modLog)
        {
            if (marketList != null) return;
            log = modLog;
            try
            {
                marketList = StoreEventManager.normalEventBlueprints;
                intelList = StoreClientListInformation.informationList;
                intelWeights = StoreClientListInformation.informationListProba;
                intelIds = StoreClientListInformation.informationEventIds;
                if (intelList.Count != intelWeights.Count || intelList.Count != intelIds.Count)
                    throw new InvalidOperationException("Native intel tables are out of sync");
                foreach (var entry in Entries)
                {
                    if (intelIds.Contains(entry.Id))
                        throw new InvalidOperationException("Duplicate Braindance news entry: " + entry.Id);
                    var blueprint = new StoreEventBlueprint(() => Create(entry), entry.Weight, entry.Id);
                    Action<StoreClient> intel = client => SetIntelDialog(client, entry);
                    Blueprints.Add(blueprint);
                    IntelDialogs.Add(intel);
                    marketList.Add(blueprint);
                    intelList.Add(intel);
                    intelWeights.Add(entry.IntelWeight);
                    intelIds.Add(entry.Id);
                }
                log?.Log("Registered 3 Braindance market events in native news and intel pools.");
            }
            catch (Exception ex)
            {
                modLog?.Warning("Braindance market events not registered: " + ex);
                Disable();
            }
        }

        internal static void Disable()
        {
            if (marketList != null)
                foreach (var blueprint in Blueprints) marketList.Remove(blueprint);
            if (intelList != null && intelWeights != null && intelIds != null)
            {
                for (int i = IntelDialogs.Count - 1; i >= 0; i--)
                {
                    int index = intelList.IndexOf(IntelDialogs[i]);
                    if (index < 0) continue;
                    intelList.RemoveAt(index);
                    if (index < intelWeights.Count) intelWeights.RemoveAt(index);
                    if (index < intelIds.Count && Equals(intelIds[index], Entries[i].Id)) intelIds.RemoveAt(index);
                }
            }
            Blueprints.Clear();
            IntelDialogs.Clear();
            marketList = intelList = intelWeights = intelIds = null;
            log = null;
        }

        private static StoreEvent Create(Entry entry)
        {
            var title = ExpansionMod.L("market_" + entry.Key + "_title");
            var news = new StoreEvent
            {
                identifier = entry.Id,
                newsName = title,
                displayName = title,
                newsDescription = ExpansionMod.L("market_" + entry.Key + "_body", Math.Abs(entry.Percent)),
                duration = entry.Days,
                importance = 4
            };
            news.InitNormalEvent();
            // These are pure market events. Do not manufacture a custom customer visit.
            news.addClientFromEventActionId = string.Empty;
            var price = new NegociationData(NativeCategory.Type, entry.Percent, title, title)
            {
                identifier = entry.Id + ".quote"
            };
            news.negociationDatas.Add(price);
            return news;
        }

        private static void SetIntelDialog(StoreClient client, Entry entry)
        {
            int earliest = Balance.Int("market.intel_delay_min", 1, 1, 365, "情报预告最短提前天数");
            int latest = Balance.Int("market.intel_delay_max", 4, 1, 365, "情报预告最长提前天数");
            int delay = RNG.GetRandomInt(earliest, Math.Max(earliest, latest));
            var news = Create(entry);

            // The vanilla information seller already has a chain. Never reuse its final
            // page as an intermediate page: the deal callback relies on that exact object.
            client.acceptDealDialogue.SetNextDialogue(null);
            DialoguePages.Append(client.acceptDealDialogue, client.displayName, ExpansionMod.L("market_" + entry.Key + "_intel"))
                .NextDialogue().Append(client.displayName, ExpansionMod.L("market_intel_timing", delay, entry.Days))
                .SetNextDialogue(client.acceptDealDialogueLastLine);
            bool delivered = false;
            client.acceptDealDialogueLastLine.SetText(client.displayName, ExpansionMod.L("market_intel_slip"))
                .SetEndAction(() =>
                {
                    if (delivered) return;
                    var manager = StoreStation.Instance.storeEventManager;
                    news.CreateAndAddSlip(delay);
                    manager.QueueFuturEvent(news, delay, true);
                    delivered = true;
                });
        }
    }
}
