using UnityEngine;
using Shields.Cards;

namespace Shields.Presentation
{
    /// <summary>
    /// Presentation for a single playing card. This renders a <see cref="PlayingCard"/>
    /// and nothing more.
    ///
    /// It never decides a card's rank, suit, value or identity, and it holds no
    /// gameplay state. The card it was handed is kept only so the view can draw itself
    /// and so a click can report which card was clicked; the authority stays in the
    /// plain C# match state, which validates anything a click claims.
    ///
    /// The card is a physical object with two printed sides: a front quad showing the
    /// card's artwork from the <see cref="CardVisualLibrary"/> and a back quad showing the
    /// shared card back, around a thin edge. Face up or face down only turns the
    /// <c>Visual</c> pivot over, so the root (moved by every animation, carrying the
    /// collider and the Charge flame) never changes. A face-down card is never given a
    /// face texture at all, so a hidden card cannot leak its identity through its art.
    /// </summary>
    [DisallowMultipleComponent]
    public class CardView : MonoBehaviour
    {
        [Header("Artwork")]
        [SerializeField] CardVisualLibrary library;

        [Tooltip("Pivot holding the front, back and edge. Turned over for a face-down card.")]
        [SerializeField] Transform visual;

        [Tooltip("Front quad. Its texture comes from the library per card.")]
        [SerializeField] Renderer frontRenderer;

        [Tooltip("Back quad. Uses the shared card-back material as is.")]
        [SerializeField] Renderer backRenderer;

        [Header("Virtual Health Marker")]
        [Tooltip("Only the Virtual Health Marker uses these labels; real cards show their artwork.")]
        [SerializeField] TextMesh centerLabel;
        [SerializeField] TextMesh cornerLabel;

        [Header("Feedback")]
        [SerializeField] Transform highlight;

        static readonly Color MarkerColor = new Color(0.62f, 0.80f, 0.66f);
        static readonly Color MarkerInk = new Color(0.08f, 0.25f, 0.12f);

        static readonly Quaternion FaceDownTurn = Quaternion.Euler(0f, 0f, 180f);

        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        static MaterialPropertyBlock _frontBlock;

        /// <summary>The card this view was told to draw. Presentation data, not authority.</summary>
        public PlayingCard Card { get; private set; }

        /// <summary>Which seat owns the card on the table. Used to ignore foreign clicks.</summary>
        public int OwnerPlayerIndex { get; private set; }

        public bool IsBound { get { return Card.IsValid; } }

        /// <summary>True while the printed front faces up (a real card or a Virtual Health Marker).</summary>
        public bool IsFaceUp { get; private set; }

        public Renderer FrontRenderer { get { return frontRenderer; } }

        /// <summary>The artwork catalogue this card draws from (shared by every card view).</summary>
        public CardVisualLibrary Library { get { return library; } }
        public Renderer BackRenderer { get { return backRenderer; } }

        /// <summary>Points this view at a card and draws its front face up.</summary>
        public void Bind(PlayingCard card, int ownerPlayerIndex)
        {
            Card = card;
            OwnerPlayerIndex = ownerPlayerIndex;

            name = card.IsValid
                ? string.Format("Card_{0}{1}", RankSymbol(card.Rank), SuitSymbol(card.Suit))
                : "Card_Unbound";

            SetLabels(string.Empty, string.Empty, MarkerInk);
            SetHighlighted(false);

            if (!card.IsValid)
            {
                // Nothing to print: an unbound card shows its back, never a guessed face.
                ShowBack();
                return;
            }

            Texture2D front = library != null ? library.Front(card) : null;
            if (front == null)
                Debug.LogError(string.Format("CardView: no front artwork for {0} in the CardVisualLibrary.", card), this);

            ShowFront(front, Color.white);
        }

        /// <summary>
        /// Draws a plain card back with no card behind it. Used for a hidden Charge and for
        /// a card in flight: the view is never given the card, so it cannot reveal it.
        /// </summary>
        public void ShowFaceDown(int ownerPlayerIndex)
        {
            Card = PlayingCard.Nothing;
            OwnerPlayerIndex = ownerPlayerIndex;
            name = "Card_FaceDown";

            SetLabels(string.Empty, string.Empty, MarkerInk);
            ShowBack();
            SetHighlighted(false);
        }

        /// <summary>
        /// Draws a Virtual Health Marker: a number only, visibly not a playing card. It has
        /// no suit, no rank, no card identity and no card artwork.
        /// </summary>
        public void ShowVirtualMarker(int value, int ownerPlayerIndex)
        {
            Card = PlayingCard.Nothing;
            OwnerPlayerIndex = ownerPlayerIndex;
            name = "VirtualHealth_" + value;

            ShowFront(Texture2D.whiteTexture, MarkerColor);
            SetLabels(value + "\nHP", "V", MarkerInk);
            SetHighlighted(false);
        }

        /// <summary>
        /// For a card shown as a readout rather than lying on the table (the centre result
        /// comparison): the printed front glows at a fixed share of its full brightness, so
        /// it reads the same whichever way it faces the tavern lamps, with only a small
        /// share left to the scene lighting. Only a face-up real card is affected.
        /// </summary>
        /// <param name="brightness">Self-lit share of the artwork, 0 to 1.</param>
        /// <param name="litShare">Share still lit by the scene, 0 to 1.</param>
        public void SetDisplayBrightness(float brightness, float litShare)
        {
            if (!IsFaceUp || !Card.IsValid || frontRenderer == null) return;

            Texture2D front = library != null ? library.Front(Card) : null;
            if (front == null) return;

            if (_frontBlock == null) _frontBlock = new MaterialPropertyBlock();
            _frontBlock.Clear();
            _frontBlock.SetColor(BaseColorId, new Color(litShare, litShare, litShare, 1f));
            _frontBlock.SetTexture(BaseMapId, front);
            _frontBlock.SetTexture(EmissionMapId, front);
            _frontBlock.SetColor(EmissionColorId, new Color(brightness, brightness, brightness, 1f));
            frontRenderer.SetPropertyBlock(_frontBlock);
        }

        public void SetHighlighted(bool on)
        {
            if (highlight != null) highlight.gameObject.SetActive(on);
        }

        /// <summary>Places this card at a slot, portrait or turned sideways for a Shield.</summary>
        public void PlaceAt(Transform slot, bool landscape)
        {
            if (slot == null) return;

            transform.SetParent(slot, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = landscape ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
            transform.localScale = Vector3.one;
        }

        // ---------------------------------------------------------------- sides

        void ShowFront(Texture front, Color color)
        {
            IsFaceUp = true;
            if (visual != null) visual.localRotation = Quaternion.identity;

            if (frontRenderer == null) return;

            if (_frontBlock == null) _frontBlock = new MaterialPropertyBlock();
            _frontBlock.Clear();
            _frontBlock.SetColor(BaseColorId, color);
            if (front != null)
            {
                _frontBlock.SetTexture(BaseMapId, front);

                // The front material's faint ambient floor shows this card's own art, so a
                // face turned away from every lamp still reads (see Card_Front.mat).
                Material material = frontRenderer.sharedMaterial;
                Color lift = material != null && material.HasProperty(EmissionColorId) ? material.GetColor(EmissionColorId) : Color.black;
                _frontBlock.SetTexture(EmissionMapId, front);
                _frontBlock.SetColor(EmissionColorId, lift * color);
            }

            frontRenderer.SetPropertyBlock(_frontBlock);
            frontRenderer.enabled = true;
        }

        void ShowBack()
        {
            IsFaceUp = false;
            if (visual != null) visual.localRotation = FaceDownTurn;

            // The front of a face-down card carries no artwork at all and is not drawn.
            if (frontRenderer != null)
            {
                frontRenderer.SetPropertyBlock(null);
                frontRenderer.enabled = false;
            }
        }

        void SetLabels(string center, string corner, Color ink)
        {
            if (centerLabel != null)
            {
                centerLabel.text = center;
                centerLabel.color = ink;
            }

            if (cornerLabel != null)
            {
                cornerLabel.text = corner;
                cornerLabel.color = ink;
            }
        }

        // ---------------------------------------------------------------- symbols

        /// <summary>Short rank label: A, 2 through 10, J, Q, K.</summary>
        public static string RankSymbol(CardRank rank)
        {
            switch (rank)
            {
                case CardRank.Ace: return "A";
                case CardRank.Jack: return "J";
                case CardRank.Queen: return "Q";
                case CardRank.King: return "K";
                default: return ((int)rank).ToString();
            }
        }

        /// <summary>Suit glyph. The built in font carries all four.</summary>
        public static string SuitSymbol(CardSuit suit)
        {
            switch (suit)
            {
                case CardSuit.Clubs: return "♣";
                case CardSuit.Diamonds: return "♦";
                case CardSuit.Hearts: return "♥";
                default: return "♠";
            }
        }

        /// <summary>Wires the prefab parts from code, so the prefab can be built headlessly.</summary>
        public void BindParts(TextMesh center, TextMesh corner, Transform highlightTransform)
        {
            centerLabel = center;
            cornerLabel = corner;
            highlight = highlightTransform;
        }

        /// <summary>Wires the artwork parts from code, so the prefab can be built headlessly.</summary>
        public void BindArtwork(CardVisualLibrary cardLibrary, Transform visualPivot, Renderer front, Renderer back)
        {
            library = cardLibrary;
            visual = visualPivot;
            frontRenderer = front;
            backRenderer = back;
        }
    }
}
