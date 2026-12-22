using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace BraindanceExpansion
{
    internal static class BraindanceMarketSelection
    {
        private const string WindowId = "braindance_expansion.market_delivery";
        private const int PageSize = 24;
        private static Session? current;
        private static int generation;

        private sealed class Session
        {
            internal readonly PlayerStore Store;
            internal readonly StoreRequest Request;
            internal readonly List<MarketSelectionEntry> Selected = new List<MarketSelectionEntry>();
            internal readonly Dictionary<Guid, GameObject> SelectionFrames = new Dictionary<Guid, GameObject>();
            internal int Page;
            internal CustomUIElement? CountLabel, Confirm;
            internal CustomUIWindow? Window;
            internal Session(PlayerStore store, StoreRequest request) { Store = store; Request = request; }
        }

        internal static void Close()
        {
            var prior = current;
            current = null;
            generation++;
            if (prior?.Window?.IsAlive == true) prior.Window.Close();
        }

        internal static void Open(StoreRequest request)
        {
            if (!PlayerStore.HasInstance || !BraindanceMarketRequests.IsActive(PlayerStore.Instance, request)) return;
            Close();
            var session = new Session(PlayerStore.Instance, request);
            current = session;
            try { Draw(session, false); }
            catch (Exception e)
            {
                Close();
                BraindanceMarketRequests.Note("selection window", e);
            }
        }

        private static void Draw(Session session, bool changed)
        {
            if (!ReferenceEquals(current, session) || !BraindanceMarketRequests.IsActive(session.Store, session.Request) ||
                !BraindanceMarketRequests.TryRead(session.Request, out var kind, out string subject) ||
                !(EmporiumEntry.Instance is EmporiumEntry shop) ||
                !(CustomUIManager.Instance is CustomUIManager manager)) { Close(); return; }

            var candidates = new List<MarketSelectionEntry>();
            var seen = new HashSet<Guid>();
            foreach (var item in shop.GetAllOwnedItems(false, true))
            {
                if (!BraindanceMarketRequests.Eligible(shop, item, kind, subject)) continue;
                if (ExpansionMod.ReadTape(item) is Tape tape && seen.Add(tape.Instance))
                    candidates.Add(new MarketSelectionEntry(item, tape));
            }
            candidates.Sort((a, b) =>
            {
                int value = a.Tape.FinishedValue().CompareTo(b.Tape.FinishedValue());
                return value != 0 ? value : a.Id.CompareTo(b.Id);
            });
            session.Selected.RemoveAll(old => !candidates.Exists(row => row.Id == old.Id &&
                ReferenceEquals(row.Item, old.Item) && old.StillSame()));
            int pages = Math.Max(1, (candidates.Count + PageSize - 1) / PageSize);
            session.Page = Math.Min(pages - 1, Math.Max(0, session.Page));

            int token = ++generation;
            session.SelectionFrames.Clear();
            session.CountLabel = null;
            session.Confirm = null;
            var ui = manager.CreateWindow(WindowId, session.Request.title, "paper");
            session.Window = ui.Handle;
            ui.UseMachineryStyle(true).SetSize(600f, 445f).SetDraggable(false).SetCloseOnEscape().OnClose(() =>
            {
                if (token == generation && ReferenceEquals(current, session))
                {
                    current = null;
                    generation++;
                }
            });
            ui.AddLabel(session.Request.requiredItemCount + " × " + session.Request.requestedItem);
            ui.AddLabel(ExpansionMod.L("market_request_selection_reward", session.Request.creditReward));
            ui.AddLabel("");
            session.CountLabel = ui.Last;
            ui.AddLabel(changed ? ExpansionMod.L("market_request_selection_changed") : ExpansionMod.L("market_request_selection_hint"));

            if (candidates.Count == 0) ui.AddWarning(ExpansionMod.L("market_request_selection_empty"));
            else
            {
                // Images are passive UI sprites, never a real inventory or a cloned GameItem.
                // Drag, sorting, dropping onto a tile, and closing cannot mutate the stock.
                ui.BeginScrollFlexible(230f).BeginGrid(6, 78f, 54f, 4f);
                for (int i = session.Page * PageSize; i < Math.Min((session.Page + 1) * PageSize, candidates.Count); i++)
                {
                    var row = candidates[i];
                    var sprite = manager.GetModSprite(ExpansionMod.Id, row.Item.spritePath, true);
                    if (sprite != null)
                        ui.AddIconButton(sprite, 52f, () => Toggle(row));
                    else ui.AddButton(row.Item.GetDisplayName(), () => Toggle(row));
                    ui.WithTooltip(Describe(row));
                    if (ui.Last?.button is Button button)
                        session.SelectionFrames[row.Id] = CreateSelectionFrame(button, sprite);
                }
                ui.End().End();
            }
            if (pages > 1)
            {
                ui.BeginRow(8f, TextAnchor.MiddleCenter);
                ui.AddButton("‹", () => { if (Valid()) { session.Page--; Draw(session, false); } });
                ui.Last?.SetInteractable(session.Page > 0);
                ui.AddLabel(ExpansionMod.L("market_request_selection_page", session.Page + 1, pages));
                ui.AddButton("›", () => { if (Valid()) { session.Page++; Draw(session, false); } });
                ui.Last?.SetInteractable(session.Page + 1 < pages);
                ui.End();
            }
            ui.BeginRow(8f, TextAnchor.MiddleCenter);
            ui.AddButton(ExpansionMod.L("market_request_selection_cancel"), () => { if (Valid()) Close(); });
            ui.AddButton(ExpansionMod.L("market_request_selection_confirm"), () =>
            {
                if (!Valid() || session.Selected.Count != session.Request.requiredItemCount) return;
                if (!BraindanceMarketRequests.Deliver(session.Store, session.Request, session.Selected))
                {
                    Draw(session, true);
                    return;
                }
                Close();
                var pc = PCUIManager.Instance;
                pc?.OnChange();
                pc?.storePC?.RefreshState();
            });
            session.Confirm = ui.Last;
            ui.End().Center().Show();
            ReaderPointerShield.Attach(session.Window.root);
            UpdateSelection();

            bool Valid() => token == generation && ReferenceEquals(current, session) &&
                session.Window?.IsAlive == true && session.Window.IsVisible &&
                BraindanceMarketRequests.IsActive(session.Store, session.Request);

            void Toggle(MarketSelectionEntry row)
            {
                if (!Valid()) return;
                var previous = session.Selected.FindIndex(x => x.Id == row.Id);
                if (previous >= 0) session.Selected.RemoveAt(previous);
                else if (!row.StillSame() || !BraindanceMarketRequests.Eligible(shop, row.Item, kind, subject))
                {
                    Draw(session, true);
                    return;
                }
                else if (session.Selected.Count < session.Request.requiredItemCount) session.Selected.Add(row);
                UpdateSelection();
            }

            void UpdateSelection()
            {
                int count = session.Selected.Count;
                session.CountLabel?.SetText(ExpansionMod.L("market_request_selection_count", count, session.Request.requiredItemCount));
                session.Confirm?.SetInteractable(count == session.Request.requiredItemCount);
                foreach (var frame in session.SelectionFrames)
                    frame.Value.SetActive(session.Selected.Exists(x => x.Id == frame.Key));
            }
        }

        // Keep the item sprite's native aspect and color. Selection is an independent
        // non-interactive overlay, so even a green item is unambiguous when selected.
        private static GameObject CreateSelectionFrame(Button button, Sprite? sprite)
        {
            foreach (var image in button.GetComponentsInChildren<Image>(true))
                if (sprite != null && image.sprite == sprite)
                {
                    image.preserveAspect = true;
                    image.color = Color.white;
                }
            button.transition = Selectable.Transition.None;
            if (sprite != null && button.targetGraphic is Image icon && icon.sprite == sprite)
                icon.color = Color.white;

            var frame = (RectTransform)new GameObject("Selection corners", typeof(RectTransform)).transform;
            frame.SetParent(button.transform, false);
            frame.anchorMin = Vector2.zero;
            frame.anchorMax = Vector2.one;
            frame.offsetMin = new Vector2(3f, 3f);
            frame.offsetMax = new Vector2(-3f, -3f);
            frame.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var color = new Color(0.62f, 0.91f, 0.72f, 1f);
            const float length = 9f, thickness = 2f;
            for (int x = 0; x <= 1; x++)
                for (int y = 0; y <= 1; y++)
                {
                    var corner = new Vector2(x, y);
                    AddArm(corner, new Vector2(length, thickness));
                    AddArm(corner, new Vector2(thickness, length));
                }
            frame.gameObject.SetActive(false);
            return frame.gameObject;

            void AddArm(Vector2 corner, Vector2 size)
            {
                var arm = (RectTransform)new GameObject("Corner", typeof(RectTransform)).transform;
                arm.SetParent(frame, false);
                arm.anchorMin = arm.anchorMax = arm.pivot = corner;
                arm.anchoredPosition = Vector2.zero;
                arm.sizeDelta = size;
                var image = arm.gameObject.AddComponent<Image>();
                image.color = color;
                image.raycastTarget = false;
            }
        }

        private static string Describe(MarketSelectionEntry row)
        {
            var details = ReaderReport.DetailLines(row.Tape, key => ExpansionMod.L(key),
                (_, value) => ExpansionMod.L("market_request_selection_delta", value));
            string original = row.Tape.Source == Guid.Empty ? ExpansionMod.L("market_request_selection_original") :
                ExpansionMod.L("native_bd_copy");
            return row.Item.GetDisplayName() + " · " + original + "\n" +
                ExpansionMod.L("market_request_selection_value", row.Item.unitValue) + "\n" + string.Join("\n", details);
        }
    }
}
