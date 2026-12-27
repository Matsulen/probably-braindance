using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BraindanceExpansion
{
    internal sealed partial class ShellPrinterPanel
    {
        private RectTransform editor = null!;
        private ShellFavorites favorites = null!;
        private Button favoriteButton = null!, undoButton = null!;
        private ShellFavoriteStar favoriteIcon = null!, tabIcon = null!;
        private Image favoriteFace = null!, stylesTab = null!, favoritesTab = null!;
        private TextMeshProUGUI workLabel = null!, stylesText = null!, favoritesText = null!;
        private GameObject stylesLine = null!, favoritesLine = null!;
        private RectTransform? gallery;
        private readonly Thumbnail?[] thumbs = new Thumbnail?[ShellFavorites.PageSize];
        private TextMeshProUGUI summary = null!, pageNumber = null!;
        private GameObject emptyLabel = null!, pager = null!;
        private bool showingFavorites;
        private int favoritePage, removedPage;
        private float undoUntil;

        private sealed class Thumbnail
        {
            internal Image Slot = null!, Artwork = null!;
            internal Button Button = null!;
            internal GameObject Selected = null!;
            internal ShellAppearance? Look;
            // Never release the borrowed original or the preview on the right.
            internal Sprite? Owned;
            internal void Release()
            {
                if (Artwork != null)
                {
                    Artwork.enabled = false;
                    Artwork.sprite = null;
                }
                ShellArt.ReleaseTemporary(Owned);
                Owned = null;
                Look = null;
            }
        }

        private ShellFavoriteStar Star(Transform parent, int x, int y, int size, Color tint, bool filled)
        {
            var star = Region(parent, "Star", x, y, size, size).gameObject.AddComponent<ShellFavoriteStar>();
            star.raycastTarget = false;
            star.color = tint;
            star.Filled = filled;
            return star;
        }

        private void BuildFavoriteControls()
        {
            favorites = new ShellFavorites(isBlack);
            var styles = Key("StylesTab", 181, 8, 65, 23, Deep, ExpansionMod.L("shell_styles"),
                () => ShowFavorites(false), out stylesTab, out stylesText);
            var saved = Key("FavoritesTab", 248, 8, 70, 23, Muted, ExpansionMod.L("shell_favorites"),
                () => ShowFavorites(true), out favoritesTab, out favoritesText);
            stylesLine = Art(styles.transform, "Active", 2, 19, 61, 2, null, Cyan).gameObject;
            favoritesLine = Art(saved.transform, "Active", 2, 19, 66, 2, null, Cyan).gameObject;
            tabIcon = Star(saved.transform, 6, 5, 11, Ink, true);
            favoritesText.rectTransform.anchoredPosition = new Vector2(36, 0);
            favoritesText.rectTransform.sizeDelta = new Vector2(96, 42);

            favoriteButton = Key("Favorite", 428, 230, 28, 23, Muted, "", ToggleFavorite,
                out favoriteFace, out _);
            favoriteIcon = Star(favoriteButton.transform, 6, 3, 17, Ink, false);
            var undo = Art(face, "UndoRemove", 336, 158, 122, 18, null, Deep);
            Label(undo.transform, "Caption", ExpansionMod.L("shell_favorite_undo"), 2, 0, 118, 18, 9, Amber, false, true);
            undoButton = Bind(undo, undo, UndoRemove, "interface_click");
            undo.gameObject.SetActive(false);
        }

        private void BuildGallery()
        {
            gallery = Region(face, "FavoriteGrid", 0, 0, Width, Height);
            Art(gallery, "Backdrop", 15, 46, 302, 211, null, new Color32(40, 34, 51, 255));
            for (int i = 0; i < thumbs.Length; i++)
            {
                int index = i, x = 23 + i % 3 * 97, y = 53 + i / 3 * 58;
                var slot = Art(gallery, "FavoriteSlot" + i, x, y, 91, 53, Sprite("bd-shell-ui-tile"));
                slot.preserveAspect = false;
                var art = Art(slot.transform, "Artwork", 5, 5, 81, 43);
                art.enabled = false;
                art.preserveAspect = true;
                art.rectTransform.pivot = new Vector2(.5f, .5f);
                art.rectTransform.anchoredPosition = new Vector2(91, -53);
                var selectedFrame = Art(slot.transform, "Selected", 0, 0, 91, 53, Sprite("bd-shell-ui-selected"));
                selectedFrame.preserveAspect = false;
                var mark = selectedFrame.transform;
                Art(mark, "Tick", 80, 5, 2, 2, null, Good);
                Art(mark, "Tick", 82, 7, 2, 2, null, Good);
                Art(mark, "Tick", 84, 5, 2, 2, null, Good);
                Art(mark, "Tick", 86, 3, 2, 2, null, Good);
                thumbs[i] = new Thumbnail { Slot = slot, Artwork = art, Selected = selectedFrame.gameObject,
                    Button = Bind(slot, slot, () => ApplyFavorite(index)) };
            }

            emptyLabel = Region(gallery, "Empty", 28, 115, 276, 57).gameObject;
            Star(emptyLabel.transform, 127, 0, 22, Amber, false);
            Label(emptyLabel.transform, "EmptyText", ExpansionMod.L("shell_favorite_empty"),
                0, 27, 276, 26, 11, Muted);
            summary = Label(gallery, "Combination", "", 23, 228, 200, 24, 9, Muted, true);
            pager = Region(gallery, "FavoritePages", 0, 0, Width, Height).gameObject;
            var previous = Art(pager.transform, "Previous", 225, 230, 20, 20, Sprite("bd-shell-ui-arrow-left"));
            var next = Art(pager.transform, "Next", 289, 230, 20, 20, Sprite("bd-shell-ui-arrow-right"));
            Bind(previous, previous, () => PageFavorites(-1), "light_click");
            Bind(next, next, () => PageFavorites(1), "light_click");
            pageNumber = Label(pager.transform, "Page", "", 245, 228, 44, 24, 9, Paper, false, true);
        }

        private void ShowFavorites(bool show)
        {
            if (!Valid() || showingFavorites == show) return;
            showingFavorites = show;
            if (show)
            {
                if (gallery == null) BuildGallery();
                int index = favorites.IndexOf(choice);
                if (index >= 0) favoritePage = index / ShellFavorites.PageSize;
            }
            else ReleaseThumbnails();
            editor.gameObject.SetActive(!show);
            gallery!.gameObject.SetActive(show);
            RefreshFavorites();
        }

        private void PageFavorites(int delta)
        {
            if (!Valid() || !showingFavorites) return;
            favoritePage = StepIndex(favoritePage, delta, favorites.Pages);
            RefreshGallery();
        }

        private void ApplyFavorite(int index)
        {
            if (!Valid() || !showingFavorites || !(favorites.At(favoritePage, index) is ShellAppearance look)) return;
            if (!ShellCatalog.CanPrintFor(look, isBlack))
            {
                favorites.Reload();
                RefreshFavorites();
                return;
            }
            // Exactly like selecting three parts by hand. Submit is still the only commit path.
            choice = look;
            Refresh();
        }

        private void ToggleFavorite()
        {
            if (!Valid()) return;
            removedPage = favorites.PageOf(choice);
            if (favorites.Toggle(choice) && !favorites.CanUndo) favoritePage = 0;
            undoUntil = favorites.CanUndo ? Time.unscaledTime + 5.8f : 0;
            RefreshFavorites();
        }

        private void UndoRemove()
        {
            if (!Valid()) return;
            if (favorites.Undo()) favoritePage = removedPage;
            undoUntil = 0;
            RefreshFavorites();
        }

        private void Update()
        {
            if (undoUntil <= 0 || Time.unscaledTime < undoUntil) return;
            undoUntil = 0;
            favorites.ForgetUndo();
            ShowUndo(false);
        }

        private void ShowUndo(bool show)
        {
            workLabel.gameObject.SetActive(!show);
            undoButton.gameObject.SetActive(show);
        }

        private void RefreshFavorites()
        {
            stylesTab.color = showingFavorites ? Muted : Deep;
            favoritesTab.color = showingFavorites ? Deep : Muted;
            stylesText.color = showingFavorites ? Ink : Cyan;
            favoritesText.color = showingFavorites ? Cyan : Ink;
            tabIcon.color = showingFavorites ? Amber : Ink;
            stylesLine.SetActive(!showingFavorites);
            favoritesLine.SetActive(showingFavorites);
            bool saved = favorites.IndexOf(choice) >= 0;
            favoriteIcon.Filled = saved;
            favoriteFace.color = saved ? Amber : Muted;
            favoriteButton.interactable = ShellCatalog.CanPrintFor(choice, isBlack);
            ShowUndo(favorites.CanUndo);
            if (showingFavorites) RefreshGallery();
        }

        private void RefreshGallery()
        {
            favoritePage = Math.Min(favoritePage, favorites.Pages - 1);
            pager.SetActive(favorites.Pages > 1);
            pageNumber.text = (favoritePage + 1) + " / " + favorites.Pages;
            emptyLabel.SetActive(favorites.Count == 0);
            summary.text = favorites.Count == 0 ? "" : ExpansionMod.L("shell_favorite_count", favorites.Count);
            for (int i = 0; i < thumbs.Length; i++)
            {
                var thumb = thumbs[i]!;
                if (!(favorites.At(favoritePage, i) is ShellAppearance look))
                {
                    if (thumb.Look.HasValue) thumb.Release();
                    thumb.Selected.SetActive(false);
                    thumb.Button.interactable = false;
                    thumb.Slot.gameObject.SetActive(favorites.Count != 0);
                    continue;
                }
                thumb.Slot.gameObject.SetActive(true);
                thumb.Button.interactable = true;
                if (!thumb.Look.HasValue || !thumb.Look.Value.Equals(look))
                {
                    thumb.Release();
                    thumb.Look = look;
                    thumb.Owned = ShellArt.CreateThumbnail(look, vertical, square, original, native);
                    thumb.Artwork.sprite = thumb.Owned ?? Sprite(original);
                    thumb.Artwork.enabled = thumb.Artwork.sprite != null;
                }
                bool selectedHere = look.Equals(choice);
                thumb.Selected.SetActive(selectedHere);
                if (selectedHere)
                    summary.text = ShellCatalog.Label(Kinds[0], look.Shape) + " · " +
                        ShellCatalog.Label(Kinds[1], look.Palette) + " · " + ShellCatalog.Label(Kinds[2], look.Screen);
            }
        }

        private void ReleaseThumbnails()
        {
            foreach (var thumb in thumbs) thumb?.Release();
        }
    }
}
