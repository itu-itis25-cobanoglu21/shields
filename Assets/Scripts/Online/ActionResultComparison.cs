using Shields.Game;

namespace Shields.Online
{
    /// <summary>What the centre result presentation compares.</summary>
    public enum ResultComparisonKind
    {
        None,

        /// <summary>[ATTACK] → [TARGET SHIELD], damage beneath.</summary>
        Attack,

        /// <summary>[CHARGE 1] + [CHARGE 2] → [TARGET SHIELD], damage beneath.</summary>
        ChargedAttack,

        /// <summary>[NEW SHIELD] ↻ [OLD SHIELD], or just [NEW SHIELD] when there was none.</summary>
        ReplaceShield
    }

    /// <summary>
    /// The centre result presentation of one resolved action, read straight from the
    /// public result: which cards are compared and the small outcome line beneath them.
    ///
    /// Pure data. It never computes an outcome: the damage, the blocked state and the
    /// elimination are the authoritative numbers the host already published. The only
    /// thing taken from outside the result is the target's Shield card for an Attack,
    /// which is public table state (an Attack never changes it).
    /// </summary>
    public struct ActionResultComparison
    {
        public ResultComparisonKind Kind;

        /// <summary>
        /// The left side: the Attack card, both Charge cards in reveal order, or the new
        /// Shield. Never a hidden card: a first Charge produces no comparison at all.
        /// </summary>
        public PublicCard[] LeadCards;

        /// <summary>The right side: the target's Shield, or the replaced Shield. Invalid when there is none.</summary>
        public PublicCard Versus;

        /// <summary>The small secondary line, e.g. "7 DAMAGE" or "BLOCKED". Empty for a Shield swap.</summary>
        public string Outcome;

        /// <summary>The published damage the outcome line was written from.</summary>
        public int Damage;

        public bool IsValid { get { return Kind != ResultComparisonKind.None; } }

        public bool HasVersus { get { return Versus.IsValid; } }

        public int LeadCount { get { return LeadCards != null ? LeadCards.Length : 0; } }

        /// <param name="result">The public, already resolved action.</param>
        /// <param name="targetShield">The target's Shield card as the table showed it
        /// before the action (public state). Only used for Attack and Charged Attack.</param>
        public static ActionResultComparison From(PublicActionResult result, PublicCard targetShield)
        {
            ActionResultComparison none = new ActionResultComparison
            {
                Kind = ResultComparisonKind.None,
                LeadCards = new PublicCard[0],
                Versus = PublicCard.None,
                Outcome = string.Empty
            };
            if (!result.Accepted || result.StoredHiddenCharge || result.TargetIndex < 0) return none;

            if (result.ActionType == TurnActionType.ReplaceShield)
            {
                if (!result.NewShieldCard.IsValid) return none;

                return new ActionResultComparison
                {
                    Kind = ResultComparisonKind.ReplaceShield,
                    LeadCards = new[] { result.NewShieldCard },
                    Versus = result.OldShieldCard,
                    Outcome = string.Empty,
                    Damage = 0
                };
            }

            bool charged = result.IsChargedAttack;
            bool attack = result.ActionType == TurnActionType.Attack;
            if (!attack && !charged) return none;

            int expected = charged ? 2 : 1;
            if (result.RevealedCardCount != expected) return none;

            PublicCard[] lead = new PublicCard[expected];
            for (int i = 0; i < expected; i++) lead[i] = result.RevealedCards[i];

            return new ActionResultComparison
            {
                Kind = charged ? ResultComparisonKind.ChargedAttack : ResultComparisonKind.Attack,
                LeadCards = lead,
                Versus = targetShield,
                Outcome = OutcomeLine(result),
                Damage = result.Damage > 0 ? result.Damage : 0
            };
        }

        /// <summary>
        /// The published outcome in the HUD's own words: "N DAMAGE" or "BLOCKED". A lethal
        /// hit reads the same as any other: death is told by the death presentation and the
        /// player HUD, not by this line.
        /// </summary>
        public static string OutcomeLine(PublicActionResult result)
        {
            return result.Damage > 0 ? result.Damage + " DAMAGE" : "BLOCKED";
        }

        /// <summary>
        /// True when this machine's own player made the move, so its screen also gets the
        /// comparison (its view is usually held on the target, away from the table centre).
        /// <paramref name="localSeat"/> is this machine's seat from the existing participant
        /// to seat mapping (offline: the local seat; online: the seat registry), negative
        /// when it has none (a spectator).
        /// </summary>
        public static bool ShowsOnActorScreen(PublicActionResult result, int localSeat)
        {
            return result.Accepted && localSeat >= 0 && result.ActorIndex == localSeat;
        }

        /// <summary>
        /// True when this machine shows the comparison over the table centre: everyone but
        /// the player who made the move, who sees it on their screen instead (never both).
        /// </summary>
        public static bool ShowsOnTable(PublicActionResult result, int localSeat)
        {
            return result.Accepted && !ShowsOnActorScreen(result, localSeat);
        }
    }
}
