using UnityEngine;
using Shields.Cards;

namespace Shields.Presentation
{
    /// <summary>
    /// The final SHIELDS card artwork: one front per rank and suit, and the single shared
    /// card back. It only translates an existing authoritative <see cref="PlayingCard"/>
    /// into a texture; it owns no card identity and decides nothing.
    ///
    /// Every machine maps cards to art locally, so no artwork is ever networked. The
    /// asset is filled from <c>Assets/cards_png/</c> by the "SHIELDS/Cards/Integrate
    /// Final Card Deck" editor command.
    /// </summary>
    [CreateAssetMenu(menuName = "SHIELDS/Card Visual Library", fileName = "CardVisualLibrary")]
    public class CardVisualLibrary : ScriptableObject
    {
        public const int SuitCount = 4;
        public const int RankCount = 13;
        public const int FrontCount = SuitCount * RankCount;

        [Tooltip("52 fronts, indexed by IndexOf(suit, rank): Clubs, Diamonds, Hearts, Spades, each Ace to King.")]
        [SerializeField] Texture2D[] fronts = new Texture2D[FrontCount];

        [Tooltip("The one card back shared by every face-down card, the draw pile and the discard pile.")]
        [SerializeField] Texture2D back;

        public Texture2D Back { get { return back; } }

        /// <summary>Slot of a rank and suit in <see cref="fronts"/>, or -1 if either is out of range.</summary>
        public static int IndexOf(CardSuit suit, CardRank rank)
        {
            int s = (int)suit;
            int r = (int)rank - 1;
            if (s < 0 || s >= SuitCount || r < 0 || r >= RankCount) return -1;
            return s * RankCount + r;
        }

        /// <summary>The front artwork for a real card, or null for no card or a missing entry.</summary>
        public Texture2D Front(PlayingCard card)
        {
            if (!card.IsValid || fronts == null) return null;

            int index = IndexOf(card.Suit, card.Rank);
            return index >= 0 && index < fronts.Length ? fronts[index] : null;
        }

#if UNITY_EDITOR
        /// <summary>Editor only: fills the catalog. Used by the deck integration command.</summary>
        public void EditorAssign(Texture2D[] orderedFronts, Texture2D cardBack)
        {
            fronts = orderedFronts;
            back = cardBack;
        }
#endif
    }
}
