using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Shields.Online;
using Shields.Presentation;

namespace Shields.Match
{
    /// <summary>
    /// The compact centre readout of a resolved action, standing above the Draw Pile and
    /// turned toward this machine's camera:
    ///
    ///   Attack          [ATTACK] → [SHIELD]            "2 DAMAGE" / "BLOCKED" beneath
    ///   Charged Attack  [CHARGE 1] + [CHARGE 2] → [SHIELD]
    ///   Replace Shield  [NEW] ↻ [OLD]                  (just [NEW] when there was no old one)
    ///
    /// The cards are real <see cref="CardView"/>s showing the final deck artwork from the
    /// same <see cref="CardVisualLibrary"/> as the table, self-lit at a fixed, slightly
    /// subdued brightness so they read whichever way they face the lamps. The small
    /// outcome line uses the screen HUD's own font (<see cref="HudOverride.HudFont"/>).
    ///
    /// When this machine's player made the move, the comparison is shown near the bottom
    /// centre of its screen INSTEAD of over the table (its view is usually held on the
    /// target, and both at once would double up); everyone else sees it over the table.
    /// Both forms come from the one <see cref="ActionResultComparison"/> and the same
    /// lifetime: the screen copy hangs from the readout's root, so it appears, gets its
    /// outcome line and leaves exactly when the table readout would.
    ///
    /// Presentation only. Everything shown comes from an <see cref="ActionResultComparison"/>
    /// built from the public result; nothing here is read back into gameplay, and nothing
    /// has a collider or takes a click.
    /// </summary>
    public sealed class ActionResultDisplay
    {
        // Height above the Draw Pile, and card size relative to the prefab.
        const float Height = 0.2f;
        const float CardScale = 1.3f;

        // Card face width in card-local units (the prefab's front quad).
        const float CardFaceWidth = 0.063f;

        const float GlyphSlot = 0.05f;
        const float Gap = 0.008f;

        // About 70-85% of a fully lit card: readable, still a notch below the table cards.
        const float DisplayBrightness = 0.8f;
        const float DisplayLitShare = 0.1f;

        // Glyphs between the cards, and the small outcome line beneath them (cap height, metres).
        const float GlyphCharacterSize = 0.0075f;
        const float OutcomeCapHeight = 0.022f;
        const float SwapIconSize = 0.04f;

        // How long the readout stays once the result has played out, and its shrink-out.
        const float OutcomeLinger = 1.4f;
        const float ShrinkOut = 0.2f;

        // The screen copy, in the HUD's 1920 x 1080 reference pixels: the same layout as the
        // readout at this many pixels per metre, standing this far above the bottom edge.
        const float ScreenPixelsPerMetre = 1100f;
        const float ScreenBottom = 120f;
        const float ScreenBrightness = 0.85f;
        const float ScreenGlyphSize = 50f;
        const float ScreenOutcomeSize = 22f;
        const int ScreenSortingOrder = 6;

        static readonly Color GlyphColor = new Color(0.93f, 0.88f, 0.78f);
        static readonly Color DamageColor = new Color(1f, 0.52f, 0.4f);
        static readonly Color BlockedColor = new Color(0.93f, 0.9f, 0.84f);

        // The soft dark pool behind the actor's screen copy (the HUD's corner pools use 0.5-0.75).
        const float ScreenPoolAlpha = 0.6f;

        static Font _font;
        static Sprite _swapIcon;

        readonly CardView _cardPrefab;
        GameObject _root;
        TMP_Text _outcome;
        TMP_Text _screenOutcome;
        RectTransform _screenRow;
        bool _onTable;
        string _outcomeText;
        Color _outcomeColor;

        public ActionResultDisplay(CardView cardPrefab)
        {
            _cardPrefab = cardPrefab;
        }

        /// <summary>True while a readout is on screen.</summary>
        public bool IsShowing { get { return _root != null; } }

        /// <summary>True while the actor's screen copy is showing.</summary>
        public bool IsShowingOnScreen { get { return _root != null && _screenRow != null; } }

        /// <summary>
        /// Shows the comparison above <paramref name="deckPoint"/> when
        /// <paramref name="onTable"/>, and near the bottom centre of the screen when
        /// <paramref name="onActorScreen"/> (this machine's player made the move; they see it
        /// there instead of over the table). The outcome line waits for
        /// <see cref="ShowOutcome"/> (the shot, or the Shield handoff) unless
        /// <paramref name="outcomeNow"/>; the readout leaves a while after that.
        /// </summary>
        public void Show(ActionResultComparison comparison, Vector3 deckPoint, bool outcomeNow, bool onTable, bool onActorScreen)
        {
            Clear();
            if (!comparison.IsValid || _cardPrefab == null) return;

            Camera view = Camera.main;
            if (view == null) return;

            Vector3 center = deckPoint + Vector3.up * Height;
            Vector3 toCamera = view.transform.position - center;
            Vector3 flat = new Vector3(toCamera.x, 0f, toCamera.z);
            if (flat.sqrMagnitude < 0.0001f) flat = -view.transform.forward;
            flat.Normalize();

            _root = new GameObject("ActionResultDisplay");
            _root.transform.position = center;

            // The root faces away from the viewer, so its +X is the viewer's right.
            _root.transform.rotation = Quaternion.LookRotation(-flat, Vector3.up);

            List<Item> items = Layout(comparison);
            float width = 0f;
            for (int i = 0; i < items.Count; i++) width += items[i].Width + (i > 0 ? Gap : 0f);

            // Over the table: only for the players watching the move. The root stays either
            // way, as the one lifetime the screen copy hangs from.
            _onTable = onTable;
            float x = -width * 0.5f;
            for (int i = 0; i < items.Count && onTable; i++)
            {
                Item item = items[i];
                Vector3 local = new Vector3(x + item.Width * 0.5f, 0f, 0f);
                x += item.Width + Gap;

                if (item.IsCard) AddCard(item.Card, local, toCamera);
                else if (item.Swap) AddSwapIcon(local);
                else AddText(item.Glyph, local, GlyphCharacterSize, GlyphColor, TextAnchor.MiddleCenter);
            }

            _outcomeText = comparison.Outcome;
            _outcomeColor = comparison.Damage > 0 ? DamageColor : BlockedColor;

            Expiry expiry = _root.AddComponent<Expiry>();
            expiry.ShrinkOut = ShrinkOut;

            if (onActorScreen) BuildScreenCopy(items, width, expiry);

            if (outcomeNow) ShowOutcome();
        }

        /// <summary>The result has played out: the outcome line appears, and the readout leaves a little later.</summary>
        public void ShowOutcome()
        {
            if (_root == null) return;

            if (_onTable && _outcome == null && !string.IsNullOrEmpty(_outcomeText))
            {
                float below = CardFaceHeight * CardScale * 0.5f + 0.01f;
                _outcome = AddWorldOutcome(_outcomeText, new Vector3(0f, -below, 0f), _outcomeColor);
            }

            if (_screenRow != null && _screenOutcome == null && !string.IsNullOrEmpty(_outcomeText))
                _screenOutcome = AddScreenOutcome(_outcomeText, _outcomeColor);

            Expiry expiry = _root.GetComponent<Expiry>();
            if (expiry != null) expiry.DestroyAt = Time.time + OutcomeLinger;
        }

        public void Clear()
        {
            if (_root != null) Object.Destroy(_root);
            _root = null;
            _outcome = null;
            _screenOutcome = null;
            _screenRow = null;
        }

        // ------------------------------------------------------------------ outcome text

        /// <summary>The outcome line in the HUD's font, as world text under the cards.</summary>
        TMP_Text AddWorldOutcome(string text, Vector3 local, Color color)
        {
            TMP_FontAsset font = OutcomeFont();
            if (font == null) return null;

            GameObject go = new GameObject("Outcome");
            go.transform.SetParent(_root.transform, false);
            go.transform.localPosition = local;
            go.transform.localRotation = Quaternion.identity;

            TextMeshPro mesh = go.AddComponent<TextMeshPro>();
            mesh.font = font;
            if (HudOverride.HudTextMaterial != null) mesh.fontSharedMaterial = HudOverride.HudTextMaterial;
            mesh.alignment = TextAlignmentOptions.Top;
            mesh.textWrappingMode = TextWrappingModes.NoWrap;
            mesh.color = color;
            mesh.text = text;
            mesh.rectTransform.pivot = new Vector2(0.5f, 1f);
            mesh.rectTransform.sizeDelta = new Vector2(0.5f, 0.05f);

            // Sized by its measured cap height, whatever the font's own metrics.
            mesh.fontSize = 1f;
            mesh.ForceMeshUpdate();
            float unit = mesh.textBounds.size.y;
            if (unit > 0.0001f) mesh.fontSize = OutcomeCapHeight / unit;

            return mesh;
        }

        /// <summary>The screen HUD's own font, or TMP's default when no screen HUD is running.</summary>
        static TMP_FontAsset OutcomeFont()
        {
            return HudOverride.HudFont != null ? HudOverride.HudFont : TMP_Settings.defaultFontAsset;
        }

        // ------------------------------------------------------------------ screen copy

        /// <summary>
        /// The actor's own copy: the same items, in the same order and proportions, near the
        /// bottom centre of the screen, above everything else in the HUD but never taking a
        /// click. It is a child of the readout, so it shares its lifetime and fade.
        /// </summary>
        void BuildScreenCopy(List<Item> items, float width, Expiry expiry)
        {
            GameObject canvasObject = new GameObject("ActorResultHud", typeof(RectTransform));
            canvasObject.layer = 5;
            canvasObject.transform.SetParent(_root.transform, false);

            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = ScreenSortingOrder;

            // The HUD's own scaling, so it sits in proportion at 1080p and 4K alike.
            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;

            expiry.Fade = canvasObject.AddComponent<CanvasGroup>();
            expiry.Fade.interactable = false;
            expiry.Fade.blocksRaycasts = false;

            float cardHeight = CardFaceHeight * CardScale * ScreenPixelsPerMetre;

            // The HUD's own soft dark pool (as under its table and beer corners), so the
            // copy reads over the bright table cards at the bottom of the view. No panel.
            Image pool = Node(canvasObject.transform, "Pool").gameObject.AddComponent<Image>();
            pool.sprite = Shields.UI.HudSprites.SoftDisc();
            pool.color = new Color(0f, 0f, 0f, ScreenPoolAlpha);
            pool.raycastTarget = false;
            pool.rectTransform.anchorMin = pool.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            pool.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            pool.rectTransform.sizeDelta = new Vector2(width * ScreenPixelsPerMetre + 420f, cardHeight + 230f);
            pool.rectTransform.anchoredPosition = new Vector2(0f, ScreenBottom + cardHeight * 0.5f - 20f);

            _screenRow = Node(canvasObject.transform, "Row");
            _screenRow.anchorMin = _screenRow.anchorMax = new Vector2(0.5f, 0f);
            _screenRow.pivot = new Vector2(0.5f, 0f);
            _screenRow.sizeDelta = new Vector2(width * ScreenPixelsPerMetre, cardHeight);
            _screenRow.anchoredPosition = new Vector2(0f, ScreenBottom);

            float x = -width * 0.5f;
            for (int i = 0; i < items.Count; i++)
            {
                Item item = items[i];
                float centre = (x + item.Width * 0.5f) * ScreenPixelsPerMetre;
                x += item.Width + Gap;

                if (item.IsCard) AddScreenCard(item.Card, centre, item.Width * ScreenPixelsPerMetre, cardHeight);
                else if (item.Swap) AddScreenSwapIcon(centre);
                else AddScreenGlyph(item.Glyph, centre, item.Width * ScreenPixelsPerMetre, cardHeight);
            }
        }

        static RectTransform Node(Transform parent, string name)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        static RectTransform Cell(RectTransform row, string name, float centre, Vector2 size)
        {
            RectTransform cell = Node(row, name);
            cell.anchorMin = cell.anchorMax = new Vector2(0.5f, 0.5f);
            cell.pivot = new Vector2(0.5f, 0.5f);
            cell.sizeDelta = size;
            cell.anchoredPosition = new Vector2(centre, 0f);
            return cell;
        }

        /// <summary>The card's own final artwork, from the same library, at the readout's brightness.</summary>
        void AddScreenCard(PublicCard card, float centre, float width, float height)
        {
            RawImage image = Cell(_screenRow, "Card", centre, new Vector2(width, height)).gameObject.AddComponent<RawImage>();
            CardVisualLibrary library = _cardPrefab != null ? _cardPrefab.Library : null;
            image.texture = library != null ? library.Front(card.ToPlayingCard()) : null;
            image.color = new Color(ScreenBrightness, ScreenBrightness, ScreenBrightness, 1f);
            image.raycastTarget = false;
        }

        void AddScreenGlyph(string glyph, float centre, float width, float height)
        {
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            Text text = Cell(_screenRow, "Glyph", centre, new Vector2(width + 20f, height)).gameObject.AddComponent<Text>();
            text.font = _font;
            text.fontSize = Mathf.RoundToInt(ScreenGlyphSize);
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.color = GlyphColor;
            text.text = glyph;
            text.raycastTarget = false;
        }

        void AddScreenSwapIcon(float centre)
        {
            float size = SwapIconSize * ScreenPixelsPerMetre;
            Image image = Cell(_screenRow, "SwapIcon", centre, new Vector2(size, size)).gameObject.AddComponent<Image>();
            image.sprite = SwapIcon();
            image.color = GlyphColor;
            image.raycastTarget = false;
        }

        TMP_Text AddScreenOutcome(string text, Color color)
        {
            TMP_FontAsset font = OutcomeFont();
            if (font == null) return null;

            RectTransform cell = Node(_screenRow, "Outcome");
            cell.anchorMin = cell.anchorMax = new Vector2(0.5f, 0f);
            cell.pivot = new Vector2(0.5f, 1f);
            cell.sizeDelta = new Vector2(600f, 34f);
            cell.anchoredPosition = new Vector2(0f, -8f);

            TextMeshProUGUI label = cell.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = font;
            if (HudOverride.HudTextMaterial != null) label.fontSharedMaterial = HudOverride.HudTextMaterial;
            label.fontSize = ScreenOutcomeSize;
            label.alignment = TextAlignmentOptions.Top;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.color = color;
            label.text = text;
            label.raycastTarget = false;
            return label;
        }

        // ------------------------------------------------------------------ layout

        const float CardFaceHeight = 0.088f;

        struct Item
        {
            public bool IsCard;
            public PublicCard Card;
            public string Glyph;
            public bool Swap;
            public float Width;
        }

        static List<Item> Layout(ActionResultComparison comparison)
        {
            float cardWidth = CardFaceWidth * CardScale;
            List<Item> items = new List<Item>();

            for (int i = 0; i < comparison.LeadCount; i++)
            {
                if (i > 0) items.Add(new Item { Glyph = "+", Width = GlyphSlot * 0.7f });
                items.Add(new Item { IsCard = true, Card = comparison.LeadCards[i], Width = cardWidth });
            }

            if (!comparison.HasVersus) return items;

            if (comparison.Kind == ResultComparisonKind.ReplaceShield)
                items.Add(new Item { Swap = true, Width = GlyphSlot });
            else
                items.Add(new Item { Glyph = "→", Width = GlyphSlot });

            items.Add(new Item { IsCard = true, Card = comparison.Versus, Width = cardWidth });
            return items;
        }

        void AddCard(PublicCard card, Vector3 local, Vector3 toCamera)
        {
            CardView view = Object.Instantiate(_cardPrefab, _root.transform);
            view.Bind(card.ToPlayingCard(), -1);
            view.SetDisplayBrightness(DisplayBrightness, DisplayLitShare);

            // Stood upright, printed side toward the local camera.
            view.transform.localPosition = local;
            view.transform.rotation = Quaternion.LookRotation(Vector3.up, toCamera);
            view.transform.localScale = Vector3.one * CardScale;

            // Presentation only: never a crosshair target.
            foreach (Collider collider in view.GetComponentsInChildren<Collider>()) collider.enabled = false;
        }

        TextMesh AddText(string text, Vector3 local, float characterSize, Color color, TextAnchor anchor)
        {
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            GameObject go = new GameObject("Text");
            go.transform.SetParent(_root.transform, false);
            go.transform.localPosition = local;

            TextMesh mesh = go.AddComponent<TextMesh>();
            mesh.font = _font;
            mesh.fontSize = 64;
            mesh.characterSize = characterSize;
            mesh.anchor = anchor;
            mesh.alignment = TextAlignment.Center;
            mesh.color = color;
            mesh.text = text;
            go.GetComponent<MeshRenderer>().sharedMaterial = _font.material;
            return mesh;
        }

        void AddSwapIcon(Vector3 local)
        {
            GameObject go = new GameObject("SwapIcon");
            go.transform.SetParent(_root.transform, false);
            go.transform.localPosition = local;

            // A sprite's visible side faces -Z; the root's +Z points away from the viewer.
            go.transform.localScale = Vector3.one * SwapIconSize;

            SpriteRenderer sprite = go.AddComponent<SpriteRenderer>();
            sprite.sprite = SwapIcon();
            sprite.color = GlyphColor;
        }

        // ------------------------------------------------------------------ swap icon

        /// <summary>
        /// Two curved arrows chasing each other round a circle (a refresh/exchange mark),
        /// painted once at runtime: white with alpha, tinted by the renderer. One unit wide.
        /// </summary>
        static Sprite SwapIcon()
        {
            if (_swapIcon != null) return _swapIcon;

            const int size = 128;
            const int samples = 3;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "ResultSwapIcon",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };

            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < samples; sy++)
                        for (int sx = 0; sx < samples; sx++)
                        {
                            float u = ((x + (sx + 0.5f) / samples) / size) * 2f - 1f;
                            float v = ((y + (sy + 0.5f) / samples) / size) * 2f - 1f;
                            if (InSwapIcon(u, v)) hits++;
                        }

                    byte alpha = (byte)Mathf.RoundToInt(255f * hits / (samples * samples));
                    pixels[y * size + x] = new Color32(255, 255, 255, alpha);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(true, true);

            _swapIcon = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
            _swapIcon.name = "ResultSwapIcon";
            return _swapIcon;
        }

        // Ring radius and half thickness, in the icon's -1..1 space.
        const float IconRadius = 0.6f;
        const float IconStroke = 0.09f;

        /// <summary>Two arcs, each ending in an arrowhead pointing clockwise.</summary>
        static bool InSwapIcon(float u, float v)
        {
            float r = Mathf.Sqrt(u * u + v * v);
            float angle = Mathf.Atan2(v, u) * Mathf.Rad2Deg;
            if (angle < 0f) angle += 360f;

            bool onRing = Mathf.Abs(r - IconRadius) <= IconStroke;
            if (onRing && ((angle >= 40f && angle <= 170f) || (angle >= 220f && angle <= 350f))) return true;

            return InArrowhead(u, v, 40f) || InArrowhead(u, v, 220f);
        }

        /// <summary>A head at the arc end at <paramref name="endDegrees"/>, pointing clockwise along the ring.</summary>
        static bool InArrowhead(float u, float v, float endDegrees)
        {
            float a = endDegrees * Mathf.Deg2Rad;
            Vector2 radial = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            Vector2 along = new Vector2(radial.y, -radial.x);
            Vector2 baseCentre = radial * IconRadius + along * 0.04f;

            Vector2 p = new Vector2(u, v) - baseCentre;
            float forward = Vector2.Dot(p, along);
            float side = Mathf.Abs(Vector2.Dot(p, radial));

            const float length = 0.34f;
            const float halfWidth = 0.25f;
            return forward >= 0f && forward <= length && side <= halfWidth * (1f - forward / length);
        }

        // ------------------------------------------------------------------ lifetime

        /// <summary>Removes the readout at its time, shrinking out over the last moment.</summary>
        sealed class Expiry : MonoBehaviour
        {
            public float DestroyAt = float.MaxValue;
            public float ShrinkOut;

            // The actor's screen copy, faded out over the same moment (a screen overlay ignores scale).
            public CanvasGroup Fade;

            void LateUpdate()
            {
                float left = DestroyAt - Time.time;
                if (left <= 0f)
                {
                    Destroy(gameObject);
                    return;
                }

                if (ShrinkOut > 0f && left < ShrinkOut)
                {
                    float k = Mathf.SmoothStep(0f, 1f, left / ShrinkOut);
                    transform.localScale = Vector3.one * k;
                    if (Fade != null) Fade.alpha = k;
                }
            }
        }
    }
}
