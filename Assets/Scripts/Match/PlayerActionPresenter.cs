using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Shields.Players;
using Shields.Presentation;
using Shields.Table;

namespace Shields.Match
{
    /// <summary>
    /// Procedural action presentation. The first Charge lives here: the LEFT hand reaches
    /// the deck, pulls the face-down card to the Charge slot on the player's left and
    /// returns, then a purple flame starts burning on the card and keeps burning while the
    /// Charge exists.
    ///
    /// Hand roles, for every action: the LEFT hand handles cards and the deck (first
    /// Charge, and the draw and throw of Attack, Replace Shield and Charged Attack); the
    /// RIGHT hand handles the weapon (draw, aim, fire, holster).
    ///
    /// It decides nothing. It is told that an action already resolved, from the same
    /// public result every machine receives, and it only moves visuals that public state
    /// already created. The card it animates is the stored Charge card that
    /// <see cref="PlayerTableArea"/> made from the public HasCharge flag: it is held
    /// hidden until the animation hands it over, so there is never a second card, and it
    /// is a plain card back with no card identity behind it.
    ///
    /// The flame is parented to that card, so it lives exactly as long as the card, which
    /// lives exactly as long as the authoritative stored Charge.
    ///
    /// The weapon (right hand), the left-hand draw and throw shared by every targeted
    /// action, and the hit reaction live in the other parts of this class. One left-hand
    /// sequence owns the hand at a time: starting one hands the hand over from the other.
    /// </summary>
    [DisallowMultipleComponent]
    public partial class PlayerActionPresenter : MonoBehaviour
    {
        [Header("First Charge Timing (seconds)")]
        [SerializeField] float handReachDuration = 0.25f;
        [SerializeField] float deckHoldDuration = 0.175f;
        [SerializeField] float cardPullDuration = 0.25f;
        [SerializeField] float handReturnDuration = 0.25f;

        [Tooltip("Delay after the card settles in the Charge slot before the flame starts.")]
        [SerializeField] float flameStartDelay = 0.075f;

        [Header("First Charge Motion")]
        [Tooltip("Gap between the palm and the top of the deck while grabbing. Small: the hand rests on the deck.")]
        [SerializeField] float palmClearance = 0.006f;

        [Tooltip("Peak height of the card's arc on its way to the Charge slot.")]
        [SerializeField] float cardArcHeight = 0.05f;

        [Tooltip("How far the hand trails the card while carrying it, as a fraction of the pull.")]
        [Range(0f, 0.3f)]
        [SerializeField] float handTrail = 0.08f;

        [Header("Charge Flame")]
        [Tooltip("Card-local burning effect, see ChargeCardFlame. Laid on the card face at the card's own scale.")]
        [SerializeField] GameObject chargeFlamePrefab;

        [Header("Robustness")]
        [Tooltip("How long a newly stored Charge card waits for its action result before it is shown directly.")]
        [SerializeField] float revealGrace = 0.35f;

        [Tooltip("How long an anticipated local reach waits at the deck for the host's confirmation.")]
        [SerializeField] float confirmTimeout = 1.5f;

        const string FlameName = "ChargeFlameVFX";

        // Just above the card's printed top side (the card is centred at 0.001 and 0.0016 thick).
        const float CardFaceTop = 0.002f;

        sealed class HandMotion
        {
            public int Seat;
            public Transform Hand;
            public Transform Palm;
            public Vector3 RestPosition;
            public Quaternion RestRotation;
            public Quaternion GrabRotation;
            public HandRig Fingers;
            public Vector3 DeckShift;
            public Coroutine Routine;
            public bool Confirmed;
            public bool Cancelled;
            public CardView Card;
        }

        struct PendingCard
        {
            public CardView Card;
            public float Since;
        }

        TableLayoutController _table;
        DeckView _deck;
        CardView _cardPrefab;
        DiscardPileView _discard;

        readonly Dictionary<int, HandMotion> _motions = new Dictionary<int, HandMotion>();
        readonly Dictionary<int, PendingCard> _pendingCards = new Dictionary<int, PendingCard>();
        readonly Dictionary<Transform, Pose> _restPoses = new Dictionary<Transform, Pose>();
        readonly List<int> _due = new List<int>();

        public void Bind(TableLayoutController table, DeckView deck, CardView cardPrefab, DiscardPileView discard)
        {
            _table = table;
            _deck = deck;
            _cardPrefab = cardPrefab;
            _discard = discard;
        }

        // ------------------------------------------------------------------ events

        /// <summary>
        /// Public state has just gained a stored Charge for this seat. The card stays
        /// hidden until an animation hands it over, or is shown directly after a short
        /// grace when no action result explains it (a late or restored state).
        /// </summary>
        public void OnChargeCardCreated(int seat, CardView card)
        {
            if (card == null) return;

            card.gameObject.SetActive(false);
            _pendingCards[seat] = new PendingCard { Card = card, Since = Time.time };
        }

        /// <summary>A first Charge resolved for this seat. Plays the full presentation.</summary>
        public void PlayFirstCharge(int seat)
        {
            HandMotion motion;
            if (_motions.TryGetValue(seat, out motion) && !motion.Confirmed && !motion.Cancelled)
            {
                // The local reach already started; carry on from where the hand is.
                motion.Confirmed = true;
                return;
            }

            StartFirstCharge(seat, true);
        }

        /// <summary>
        /// Cosmetic only: starts the local player's reach before the host answers, so the
        /// key press feels immediate. Nothing moves past the deck until
        /// <see cref="PlayFirstCharge"/> confirms it; otherwise the hand simply returns.
        /// </summary>
        public void AnticipateFirstCharge(int seat)
        {
            if (_motions.ContainsKey(seat)) return;

            StartFirstCharge(seat, false);
        }

        /// <summary>The host refused the anticipated action: bring the hands back.</summary>
        public void CancelAnticipation(int seat)
        {
            HandMotion motion;
            if (_motions.TryGetValue(seat, out motion) && !motion.Confirmed) motion.Cancelled = true;

            CancelThrowAnticipation(seat);
        }

        /// <summary>
        /// A Charge card is back on the table because the presenter is still showing the
        /// state from before a Charged Attack or an interrupting hit. It was already seen
        /// stored, so it shows at once, burning, without its draw animation.
        /// </summary>
        public void RestoreChargeCard(int seat, CardView card)
        {
            if (card == null) return;

            card.gameObject.SetActive(true);
            StartFlame(card, true);
        }

        /// <summary>Stops every animation, restores every hand and shows any held card.</summary>
        public void Clear()
        {
            ReleaseAllWeapons();
            ClearThrows();
            ClearHitReactions();
            foreach (int seat in new List<int>(_motions.Keys)) StopMotion(seat);
            foreach (int seat in new List<int>(_pendingCards.Keys)) RevealPending(seat, true);

            _motions.Clear();
            _pendingCards.Clear();
            _restPoses.Clear();
        }

        void Update()
        {
            if (_pendingCards.Count == 0) return;

            _due.Clear();
            foreach (KeyValuePair<int, PendingCard> pending in _pendingCards)
            {
                if (pending.Value.Card == null) { _due.Add(pending.Key); continue; }

                // An animation for this seat will hand the card over itself.
                if (_motions.ContainsKey(pending.Key)) continue;

                if (Time.time - pending.Value.Since >= revealGrace) _due.Add(pending.Key);
            }

            for (int i = 0; i < _due.Count; i++) RevealPending(_due[i], true);
        }

        // ------------------------------------------------------------------ first Charge

        void StartFirstCharge(int seat, bool confirmed)
        {
            // LEFT hand = cards and the deck, RIGHT hand = the weapon. A weapon drawn for a
            // targeting that ended is put away as usual, and the left hand leaves whatever
            // targeted pose it held (from where it is: no snap).
            EndWeaponAim(seat);
            ReleaseLeftHandForFirstCharge(seat);
            StopMotion(seat);

            PlayerCharacter player = _table != null ? _table.GetPlayer(seat) : null;
            Transform hand = CardDrawHand(player);

            if (hand == null || _deck == null)
            {
                // Nothing to animate with: show the result directly.
                if (confirmed) RevealPending(seat, false);
                return;
            }

            // A drink in progress lets go of the hand (and re-seeds its true rest) first.
            System.Action<int> claimed = LeftHandClaimed;
            if (claimed != null) claimed(seat);

            Pose rest = RestPoseOf(hand);

            HandMotion motion = new HandMotion
            {
                Seat = seat,
                Hand = hand,
                Palm = hand.Find("PalmContact"),
                RestPosition = rest.position,
                RestRotation = rest.rotation,
                Fingers = CardDrawFingers(player),
                Confirmed = confirmed
            };
            motion.GrabRotation = FlatGrabRotation(motion, player);
            motion.DeckShift = DeckShift(player);
            SetFingers(motion.Fingers, HandPoseId.DeckReach, handReachDuration);

            _motions[seat] = motion;
            motion.Routine = StartCoroutine(FirstChargeRoutine(motion));
        }

        IEnumerator FirstChargeRoutine(HandMotion m)
        {
            // Reach: fast out of rest, easing into the grab point on the deck while the
            // hand turns flat, palm down and parallel to the tabletop.
            Vector3 from = m.Hand.localPosition;
            Quaternion fromRotation = m.Hand.localRotation;
            for (float elapsed = 0f; elapsed < handReachDuration; elapsed += Time.deltaTime)
            {
                if (m.Hand == null) { Finish(m); yield break; }

                float e = EaseOutCubic(elapsed / handReachDuration);
                m.Hand.localRotation = Quaternion.Slerp(fromRotation, m.GrabRotation, e);
                m.Hand.localPosition = Vector3.LerpUnclamped(from, GrabLocal(m), e);
                yield return null;
            }

            // Hold: "grab card", the flat hand resting on the deck. Also waits here for the
            // host when the reach was anticipated.
            SetFingers(m.Fingers, HandPoseId.ChargeGrab, DeckContactBlend);
            float held = 0f;
            while (held < deckHoldDuration || (!m.Confirmed && !m.Cancelled && held < deckHoldDuration + confirmTimeout))
            {
                if (m.Hand == null) { Finish(m); yield break; }

                m.Hand.localRotation = m.GrabRotation;
                m.Hand.localPosition = GrabLocal(m);
                held += Time.deltaTime;
                yield return null;
            }

            if (m.Confirmed)
            {
                // The card normally exists already: the snapshot lands before the result.
                for (float waited = 0f; (m.Card = TakePending(m.Seat)) == null && waited < revealGrace; waited += Time.deltaTime)
                    yield return null;

                yield return PullCard(m);
            }

            yield return ReturnHand(m);

            Finish(m);
        }

        IEnumerator PullCard(HandMotion m)
        {
            Transform slot = m.Card != null ? m.Card.transform.parent : null;
            Vector3 start = _deck.TopCenter;
            Quaternion startRotation = _deck.transform.rotation;

            if (m.Card != null) m.Card.gameObject.SetActive(true);
            SetFingers(m.Fingers, HandPoseId.ChargeCarry, DeckContactBlend);

            for (float elapsed = 0f; elapsed < cardPullDuration; elapsed += Time.deltaTime)
            {
                if (m.Hand == null) yield break;

                float t = elapsed / cardPullDuration;

                if (m.Card != null && slot != null)
                {
                    float e = Smooth(t);
                    m.Card.transform.SetPositionAndRotation(
                        CardPath(start, slot.position, e),
                        Quaternion.Slerp(startRotation, slot.rotation, e));
                }

                // The flat hand carries the card, a touch behind it.
                Vector3 end = slot != null ? slot.position : start;
                Vector3 carried = CardPath(start, end, Smooth(Mathf.Clamp01(t - handTrail)));
                m.Hand.localRotation = m.GrabRotation;
                m.Hand.localPosition = HandLocalForPalm(m, carried + m.DeckShift * (1f - Smooth(t)) + Vector3.up * palmClearance, m.GrabRotation);

                yield return null;
            }

            // Settle exactly in the slot the public state uses.
            if (m.Card != null && slot != null) m.Card.PlaceAt(slot, false);
        }

        IEnumerator ReturnHand(HandMotion m)
        {
            if (m.Hand == null) yield break;

            bool flameStarted = m.Card == null;
            float sinceSettled = 0f;

            // The fingers relax back to idle over the way home.
            if (m.Fingers != null) m.Fingers.ClearPose(HandPoseLayer.Action, handReturnDuration);

            Vector3 from = m.Hand.localPosition;
            Quaternion fromRotation = m.Hand.localRotation;
            for (float elapsed = 0f; elapsed < handReturnDuration; elapsed += Time.deltaTime)
            {
                if (m.Hand == null) yield break;

                float e = EaseInOutCubic(elapsed / handReturnDuration);
                m.Hand.localPosition = Vector3.LerpUnclamped(from, m.RestPosition, e);
                m.Hand.localRotation = Quaternion.Slerp(fromRotation, m.RestRotation, e);

                if (!flameStarted && sinceSettled >= flameStartDelay) flameStarted = StartFlame(m.Card, false);
                sinceSettled += Time.deltaTime;

                yield return null;
            }

            RestoreRest(m);

            // A start delay longer than the return still waits its full time.
            for (; !flameStarted && sinceSettled < flameStartDelay; sinceSettled += Time.deltaTime)
                yield return null;

            if (!flameStarted) StartFlame(m.Card, false);
        }

        void StopMotion(int seat)
        {
            HandMotion motion;
            if (!_motions.TryGetValue(seat, out motion)) return;

            if (motion.Routine != null) StopCoroutine(motion.Routine);
            RestoreRest(motion);

            // A card already in the air goes straight to its slot, burning.
            if (motion.Card != null)
            {
                Transform slot = motion.Card.transform.parent;
                if (slot != null) motion.Card.PlaceAt(slot, false);
                motion.Card.gameObject.SetActive(true);
                StartFlame(motion.Card, true);
            }

            _motions.Remove(seat);
        }

        void Finish(HandMotion m)
        {
            RestoreRest(m);

            HandMotion current;
            if (_motions.TryGetValue(m.Seat, out current) && current == m) _motions.Remove(m.Seat);
        }

        static void RestoreRest(HandMotion m)
        {
            if (m.Fingers != null) m.Fingers.ClearPose(HandPoseLayer.Action, InterruptBlend);
            if (m.Hand == null) return;

            m.Hand.localPosition = m.RestPosition;
            m.Hand.localRotation = m.RestRotation;
        }

        /// <summary>
        /// The prefab pose, captured the first time this hand is used. Nothing else moves
        /// the hand and every animation restores it, so repeats can never drift.
        /// </summary>
        Pose RestPoseOf(Transform hand)
        {
            Pose rest;
            if (!_restPoses.TryGetValue(hand, out rest))
            {
                rest = new Pose(hand.localPosition, hand.localRotation);
                _restPoses[hand] = rest;
            }

            return rest;
        }

        /// <summary>
        /// Tells the presenter a part's true rest pose (local) if it has not captured one yet.
        /// Used by cosmetic animations that move a hand, so a gameplay action starting
        /// mid-animation never mistakes the moved pose for the rest pose.
        /// </summary>
        public void SeedRestPose(Transform part, Pose localRest)
        {
            if (part != null && !_restPoses.ContainsKey(part)) _restPoses[part] = localRest;
        }

        /// <summary>True while the weapon (draw, aim, fire, holster) owns the seat's right hand.</summary>
        public bool IsRightHandBusy(int seat)
        {
            return _weapons.ContainsKey(seat);
        }

        /// <summary>
        /// The hand that draws every card from the deck, for every action (first Charge,
        /// Attack, Replace Shield, Charged Attack): always the LEFT. The right hand is the
        /// weapon's.
        /// </summary>
        public static Transform CardDrawHand(PlayerCharacter player)
        {
            return player != null ? player.LeftHandAnchor : null;
        }

        /// <summary>The finger rig of <see cref="CardDrawHand"/>.</summary>
        public static HandRig CardDrawFingers(PlayerCharacter player)
        {
            return player != null ? player.LeftHand : null;
        }

        // ------------------------------------------------------------------ cards and flame

        CardView TakePending(int seat)
        {
            PendingCard pending;
            if (!_pendingCards.TryGetValue(seat, out pending)) return null;

            _pendingCards.Remove(seat);
            return pending.Card;
        }

        void RevealPending(int seat, bool settled)
        {
            CardView card = TakePending(seat);
            if (card == null) return;

            card.gameObject.SetActive(true);
            StartFlame(card, settled);
        }

        /// <summary>
        /// Lights the card's top face, parented to the card in card-local space so it never
        /// moves on the card and is destroyed with it. Settled skips the fade-in, for a
        /// Charge nobody saw stored.
        /// </summary>
        bool StartFlame(CardView card, bool settled)
        {
            if (card == null || chargeFlamePrefab == null) return true;
            if (card.transform.Find(FlameName) != null) return true;

            GameObject flame = Instantiate(chargeFlamePrefab, card.transform, false);
            flame.name = FlameName;

            flame.transform.localPosition = Vector3.up * CardFaceTop;
            flame.transform.localRotation = Quaternion.identity;
            flame.transform.localScale = Vector3.one;

            ChargeCardFlame burning = flame.GetComponent<ChargeCardFlame>();
            if (burning != null) burning.Ignite(settled);

            return true;
        }

        // ------------------------------------------------------------------ geometry

        /// <summary>
        /// The hand's local rotation for the grab: back of the hand straight up, so it lies
        /// flat and parallel to the tabletop, fingers level and pointing from the seat to
        /// the deck. Built from the hand's own axes, so it holds for every seat.
        /// </summary>
        Quaternion FlatGrabRotation(HandMotion m, PlayerCharacter player)
        {
            Vector3 fingers, back;
            RestAxesOf(m.Fingers, m.Hand, leftHandFingerAxis, leftHandBackAxis, out fingers, out back);

            Quaternion world = FlatHandWorldRotation(player, fingers, back);

            Quaternion parent = m.Hand.parent != null ? m.Hand.parent.rotation : Quaternion.identity;
            return Quaternion.Inverse(parent) * world;
        }

        /// <summary>
        /// The hand's own resting finger and back-of-hand directions in its anchor's space,
        /// read from its rig so they match the actual hand model. The serialized axes are
        /// only the fallback for a hand without a rig.
        /// </summary>
        static void RestAxesOf(HandRig rig, Transform hand, Vector3 fallbackFingers, Vector3 fallbackBack,
            out Vector3 fingers, out Vector3 back)
        {
            if (rig == null || !rig.RestAxes(hand, out fingers, out back))
            {
                fingers = fallbackFingers;
                back = fallbackBack;
            }
        }

        // How far PalmContact sits behind the knuckle line, along the fingers of the flat hand
        // on the deck (measured on the final hand).
        const float DeckPalmToKnuckle = 0.037f;

        // The knuckle line lands this far in from the deck's near edge: the fingers lie along the
        // top card and the palm stays off the deck, toward its own player.
        const float DeckKnuckleInset = 0.005f;

        // With the palm off the deck nothing holds it at its clearance height, so the hand comes
        // down this much until the fingers rest on the top card instead of hovering over it.
        const float DeckFingerDrop = 0.007f;

        /// <summary>
        /// How far a resting palm moves off the deck's centre so the knuckle line lands just
        /// inside the near edge from every seat and the fingers lie on the cards the same way
        /// (the deck does not turn to face anyone, so its edge is nearer from some seats than others).
        /// </summary>
        Vector3 DeckShift(PlayerCharacter player)
        {
            Vector3 forward = _deck.TopCenter - player.transform.position;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-6f) return Vector3.zero;
            forward.Normalize();
            return forward * (DeckKnuckleInset - _deck.TopReach(-forward) - DeckPalmToKnuckle) + Vector3.down * DeckFingerDrop;
        }

        // ------------------------------------------------------------------ finger poses

        // Fingers settling onto the deck or card, and opening when an action is cut short.
        const float DeckContactBlend = 0.1f;
        const float InterruptBlend = 0.1f;

        /// <summary>Poses a hand for a gameplay action (the top pose layer: it overrides grips and emotes).</summary>
        static void SetFingers(HandRig rig, HandPoseId pose, float blend)
        {
            if (rig != null) rig.SetPose(HandPoseLayer.Action, pose, blend);
        }

        /// <summary>
        /// World rotation that lays a hand flat, back of the hand straight up, fingers level
        /// and pointing from the seat to the deck, given the hand's own resting axes.
        /// </summary>
        Quaternion FlatHandWorldRotation(PlayerCharacter player, Vector3 fingerAxis, Vector3 backAxis)
        {
            Vector3 forward = _deck.TopCenter - player.transform.position;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = player.transform.forward;

            Quaternion handFrame = Quaternion.LookRotation(fingerAxis, backAxis);
            return Quaternion.LookRotation(forward.normalized, Vector3.up) * Quaternion.Inverse(handFrame);
        }

        /// <summary>Where the hand goes so its palm rests on the deck in the flat grab pose.</summary>
        Vector3 GrabLocal(HandMotion m)
        {
            return HandLocalForPalm(m, _deck.TopCenter + m.DeckShift + Vector3.up * palmClearance, m.GrabRotation);
        }

        /// <summary>The hand's local position that puts its palm on a world point at a given rotation.</summary>
        static Vector3 HandLocalForPalm(HandMotion m, Vector3 palmWorld, Quaternion handLocalRotation)
        {
            return HandLocalForPalm(m.Hand, m.Palm, palmWorld, handLocalRotation);
        }

        static Vector3 HandLocalForPalm(Transform hand, Transform palm, Vector3 palmWorld, Quaternion handLocalRotation)
        {
            Vector3 palmLocal = palm != null ? palm.localPosition : Vector3.zero;

            if (hand.parent == null) return palmWorld - handLocalRotation * palmLocal;

            // Work in the parent's space: the palm sits at handPosition + rotation * palmLocal.
            return hand.parent.InverseTransformPoint(palmWorld) - handLocalRotation * palmLocal;
        }

        Vector3 CardPath(Vector3 from, Vector3 to, float t)
        {
            return Vector3.LerpUnclamped(from, to, t) + Vector3.up * (cardArcHeight * Mathf.Sin(t * Mathf.PI));
        }

        // ------------------------------------------------------------------ easing

        static float EaseOutCubic(float t)
        {
            t = 1f - Mathf.Clamp01(t);
            return 1f - t * t * t;
        }

        static float EaseInOutCubic(float t)
        {
            t = Mathf.Clamp01(t);
            return t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) * 0.5f;
        }

        static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
