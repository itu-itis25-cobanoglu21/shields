using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Shields.Cards;
using Shields.Players;
using Shields.Presentation;
using Shields.Table;

namespace Shields.Match
{
    /// <summary>
    /// The presentation shared by every targeted action: Attack, Replace Shield and the
    /// second Charge (Charged Attack). The first Charge keeps its own right-hand sequence.
    ///
    ///   Anticipation - the body leans toward the table centre around its fixed base and
    ///                  the LEFT hand rests flat on the Draw Pile while a target is chosen.
    ///                  An Attack draws the weapon with the right hand at the same time.
    ///                  A Charged Attack instead pulls a face-down card from the Draw Pile
    ///                  onto the stored Charge card (on the player's left) and holds the
    ///                  burning stack down, the Charge fire spreading onto the left hand,
    ///                  while the right hand aims the weapon as for an Attack.
    ///   Throw        - once the result is known, the left hand lifts a face-down card and
    ///                  sends it to the target's <see cref="PlayerTableArea.ActionRevealAnchor"/>.
    ///                  A Charged Attack throws both Charge cards, landing side by side.
    ///   Reveal       - only on landing does the card (or pair) show its face.
    ///   Read         - a pause so everyone can read the card, then a dramatic hold.
    ///   Resolution   - the held weapon fires (Attack, Charged Attack), or the card slides
    ///                  into the target's Shield slot (Replace Shield).
    ///   Return       - lean and hand back to rest; an Attack card goes to the discard pile.
    ///
    /// Presentation only. The card that flies is a temporary view with no collider and no
    /// identity until it lands, and the face it then shows comes from the public action
    /// result. The second-Charge card pulled onto the stack before a target is chosen is a
    /// plain card back too: it is not a drawn card, does not touch the deck, its count or
    /// its order, and nothing is drawn until the host resolves the chosen target. The
    /// authoritative cards stay with the public state; the caller is told when to reveal
    /// and when to let the result's state show.
    /// </summary>
    public partial class PlayerActionPresenter
    {
        [Header("Targeted Action: Attack / Replace Shield / Charged Attack")]
        [Tooltip("Left hand from rest onto the Draw Pile. The body leans in over the same time.")]
        [SerializeField] float leftHandReachDuration = 0.25f;

        [Tooltip("Forward lean toward the table centre while the action waits for its target, in degrees. The base stays put.")]
        [Range(0f, 10f)]
        [SerializeField] float targetingLeanAngle = 4f;

        [Tooltip("Shortest rest of the hand on the Draw Pile before the card is drawn, so a bot's or a remote player's action still reads.")]
        [SerializeField] float minimumDeckHold = 0.3f;

        [Tooltip("Drawn card from the Draw Pile to the target's ActionRevealAnchor.")]
        [SerializeField] float cardThrowDuration = 0.3f;

        [Tooltip("Pause on the revealed card before the result plays out (the shot, or the Shield handoff).")]
        [SerializeField] float resultReadDelay = 0.85f;

        [Tooltip("Extra dramatic hold after the read pause of an Attack or Charged Attack, before the weapon fires.")]
        [SerializeField] float attackAnticipationHold = 0.7f;

        [Tooltip("Extra dramatic hold after the read pause of a Replace Shield, before the new card moves onto the old Shield.")]
        [SerializeField] float shieldAnticipationHold = 0.7f;

        [Tooltip("Left hand back to rest. The lean eases out over the same time.")]
        [SerializeField] float leftHandReturnDuration = 0.25f;

        [Tooltip("Revealed card from the ActionRevealAnchor into the target's Shield slot.")]
        [SerializeField] float shieldHandoffDuration = 0.25f;

        [Tooltip("How long a revealed Attack card stays after the shot before it goes to the discard pile.")]
        [SerializeField] float landedCardLinger = 0.6f;

        [SerializeField] float discardSlideDuration = 0.3f;

        [Tooltip("Fraction of the throw the hand carries the card before letting it fly on.")]
        [Range(0.1f, 1f)]
        [SerializeField] float throwHandFollow = 0.4f;

        [Tooltip("Peak height of the drawn card's arc.")]
        [SerializeField] float throwArcHeight = 0.12f;

        [Tooltip("A clicked target the host has not confirmed is dropped after this long.")]
        [SerializeField] float unconfirmedThrowTimeout = 3f;

        [Tooltip("Direction the left hand's fingers point in its resting local space (the right hand's, mirrored).")]
        [SerializeField] Vector3 leftHandFingerAxis = new Vector3(-0.365f, -0.930f, -0.039f);

        [Tooltip("Direction the back of the left hand faces in its resting local space. Turned straight up on the deck.")]
        [SerializeField] Vector3 leftHandBackAxis = new Vector3(-0.491f, 0.156f, 0.857f);

        [Header("Charged Attack: Left Hand On The Charge Stack")]
        [Tooltip("How long the flat left hand grips the top card of the Draw Pile before pulling the face-down card onto the stored Charge.")]
        [SerializeField] float stackGrabHold = 0.1f;

        [Tooltip("The palm rests this far from the stack's centre toward the player, so the fingers cover the cards.")]
        [SerializeField] float stackPalmBack = 0.02f;


        [Tooltip("A cancelled Charged Attack slides its face-down presentation card back onto the Draw Pile over this long.")]
        [SerializeField] float proxyReturnDuration = 0.2f;

        sealed class ThrowMotion
        {
            public int Seat;
            public PlayerCharacter Player;
            public Transform Hand;
            public Transform Palm;
            public Pose Rest;
            public Quaternion FlatWorld;
            public HandRig Fingers;
            public Vector3 DeckShift;
            public bool Released;
            public float StartedAt;
            public float RestingSince;
            public Coroutine Routine;
            public Coroutine HandRoutine;

            // Charged Attack: the left hand holds the Charge stack instead of the deck.
            public bool Charged;
            public Transform StackSlot;
            public Vector3 StackShift;

            // The face-down presentation card on the stored Charge. Not a drawn card: it has
            // no identity, and becomes the second card's view only once the result is known.
            public CardView Proxy;

            // The stored Charge card's stand-in, thrown beside the second, and the stored
            // card itself, hidden in its slot meanwhile.
            public CardView Partner;
            public PlayingCard PartnerDrawn;
            public CardView HiddenStored;

            public GameObject HandFlame;

            // Anticipation: the local click before the host answers, or a cancel.
            public bool TargetChosen;
            public float TargetChosenAt;
            public bool Cancelled;

            // From the confirmed public result.
            public bool Confirmed;
            public int Target = -1;
            public PlayingCard Drawn;
            public bool BecomesShield;
            public bool Shot;
            public int Damage;
            public int Seed;
            public WeaponRig Rig;
            public Action OnReveal;
            public Action OnResolve;

            public CardView Card;
        }

        readonly Dictionary<int, ThrowMotion> _throws = new Dictionary<int, ThrowMotion>();

        // Presentation cards of a called-off Charged Attack on their way back to the deck.
        readonly List<GameObject> _retiringProxies = new List<GameObject>();


        // Where the presentation card lies on the stored Charge, in the Charge slot's space
        // (card-local units): on top of it, nudged off it a little and turned a touch, so
        // both cards read as a stack of two.
        static readonly Vector3 ProxyStackOffset = new Vector3(0.006f, 0.0018f, -0.005f);
        const float ProxyStackYaw = 5f;

        // Top of the two-card stack above the Charge slot, in card-local units.
        const float StackTop = 0.004f;

        // The two Charge cards land this far left and right of the reveal anchor (card-local
        // units: a card is 0.063 wide), clear of each other and of the target's own cards.
        const float PairHalfSpacing = 0.036f;

        // Finger timing for the card: closing on it, flicking open at the release, and how
        // long the open hand holds before relaxing on the way home.
        const float CardPickupBlend = 0.08f;
        const float CardReleaseBlend = 0.06f;
        const float CardReleaseHold = 0.1f;

        /// <summary>
        /// Raised with the seat just before a card draw (a targeted action or a first
        /// Charge) takes that seat's left hand,
        /// before its rest pose is read. Cosmetic users of the hand (beer drinking) must give
        /// it up at once: gameplay presentation always wins.
        /// </summary>
        public event Action<int> LeftHandClaimed;

        /// <summary>True while a card draw owns the seat's left hand: a first Charge, or a targeted action (anticipation, throw or return).</summary>
        public bool IsLeftHandBusy(int seat)
        {
            return _throws.ContainsKey(seat) || _motions.ContainsKey(seat);
        }

        /// <summary>
        /// A first Charge takes the left hand: an unconfirmed targeting pose is given up
        /// from where the hand is (its stack card back to the deck, its fire out), and a
        /// still-playing earlier action finishes at once.
        /// </summary>
        void ReleaseLeftHandForFirstCharge(int seat)
        {
            ThrowMotion motion;
            if (!_throws.TryGetValue(seat, out motion)) return;

            if (motion.Confirmed)
            {
                StopThrow(motion, true);
                return;
            }

            SetLean(motion.Player, Vector3.zero, 0f, leftHandReturnDuration);
            Handover(motion);
        }

        // ------------------------------------------------------------------ events

        /// <summary>
        /// The local player chose Attack, Replace Shield or Charged Attack and is now picking
        /// a target: lean in and rest the left hand on the Draw Pile, or for a Charged Attack
        /// pull a face-down presentation card onto the stored Charge and hold the burning
        /// stack down. Idempotent, so switching between Attack and Replace Shield keeps the
        /// pose; switching to or from a Charged Attack moves the hand from where it is.
        ///
        /// Nothing is drawn here: the card on the stack is a plain card back that touches
        /// neither the deck nor its count. The real second card is drawn by the host only
        /// once a target is chosen, and arrives through <see cref="PlayTargetedAction"/>.
        /// </summary>
        public void BeginTargeting(int seat, bool chargedAttack)
        {
            ThrowMotion motion;
            if (_throws.TryGetValue(seat, out motion))
            {
                if (motion.Confirmed) return;
                if (!motion.Cancelled && (motion.Charged == chargedAttack || motion.TargetChosen)) return;

                // On its way home after a cancel, or moving between the deck and the Charge
                // stack: start over from where the hand is.
                Handover(motion);
            }

            StartThrow(seat, chargedAttack);
        }

        /// <summary>
        /// Targeting ended without a chosen target (cancelled, switched to a first Charge):
        /// back to idle. A clicked or confirmed target finishes on its own.
        /// </summary>
        public void EndTargeting(int seat)
        {
            ThrowMotion motion;
            if (_throws.TryGetValue(seat, out motion) && !motion.Confirmed && !motion.TargetChosen) motion.Cancelled = true;
        }

        /// <summary>
        /// Cosmetic: the local player clicked a target and the host has not answered. The
        /// hand keeps waiting on the deck; a refusal or a timeout brings it back.
        /// </summary>
        public void ChooseThrowTarget(int seat)
        {
            ThrowMotion motion;
            if (!_throws.TryGetValue(seat, out motion) || motion.Confirmed || motion.Cancelled) return;

            motion.TargetChosen = true;
            motion.TargetChosenAt = Time.time;
        }

        void CancelThrowAnticipation(int seat)
        {
            ThrowMotion motion;
            if (_throws.TryGetValue(seat, out motion) && !motion.Confirmed) motion.Cancelled = true;
        }

        /// <summary>
        /// A targeted action resolved, from the public result. Plays the draw, the hidden
        /// throw and the landing reveal, then the result itself after the read delay and
        /// the dramatic hold.
        ///
        /// <paramref name="storedCharge"/> is the stored Charge card of a Charged Attack, as
        /// the result revealed it (invalid for anything else): both Charge cards are thrown
        /// and land side by side, <paramref name="storedCharge"/> and <paramref name="drawn"/>.
        ///
        /// <paramref name="onReveal"/> runs the instant the card lands face up;
        /// <paramref name="onResolve"/> runs when the result plays out (the shot fires, or
        /// the card reaches the Shield slot). Both always run exactly once, unless the whole
        /// presentation is cleared.
        /// </summary>
        public void PlayTargetedAction(int seat, int target, PlayingCard drawn, PlayingCard storedCharge,
            bool becomesShield, bool shot, int damage, int seed, Action onReveal, Action onResolve)
        {
            bool charged = storedCharge.IsValid;

            ThrowMotion motion;
            if (_throws.TryGetValue(seat, out motion) && (motion.Confirmed || motion.Cancelled))
            {
                // An earlier action of this seat is still playing, or the hand is on its way
                // home from a cancel: finish that at once and start this one cleanly.
                StopThrow(motion, true);
                motion = null;
            }
            else if (motion != null && motion.Charged != charged)
            {
                // The anticipated pose was for the other kind of action: carry on from where
                // the hand is into the right one.
                Handover(motion);
                motion = null;
            }

            if (motion == null) motion = StartThrow(seat, charged);

            if (motion == null)
            {
                // Nothing to animate with: everything shows at once.
                if (onReveal != null) onReveal();
                if (shot) PlayAttack(seat, target, damage, seed);
                if (onResolve != null) onResolve();
                return;
            }

            motion.Confirmed = true;
            motion.Target = target;
            motion.Drawn = drawn;
            motion.PartnerDrawn = storedCharge;
            motion.BecomesShield = becomesShield;
            motion.Shot = shot;
            motion.Damage = Mathf.Max(0, damage);
            motion.Seed = seed;
            motion.OnReveal = onReveal;
            motion.OnResolve = onResolve;

            if (!shot) return;

            // The weapon locks on now and stays there; it fires only once the card is read.
            motion.Rig = Lock(seat, target, true);
            if (motion.Rig == null) return;

            motion.Rig.Damage = motion.Damage;
            motion.Rig.Seed = seed;
            motion.Rig.HoldFire = true;
        }

        // ------------------------------------------------------------------ sequence

        ThrowMotion StartThrow(int seat, bool charged)
        {
            PlayerCharacter player = _table != null ? _table.GetPlayer(seat) : null;
            Transform hand = CardDrawHand(player);
            if (hand == null || _deck == null || _cardPrefab == null) return null;

            // A first Charge still on the left hand ends at once: its card goes to its slot.
            StopMotion(seat);

            // A drink in progress lets go of the hand (and re-seeds its true rest) first.
            Action<int> claimed = LeftHandClaimed;
            if (claimed != null) claimed(seat);

            Pose rest = RestPoseOf(hand);

            Vector3 fingers, back;
            RestAxesOf(CardDrawFingers(player), hand, leftHandFingerAxis, leftHandBackAxis, out fingers, out back);

            ThrowMotion motion = new ThrowMotion
            {
                Seat = seat,
                Player = player,
                Hand = hand,
                Palm = hand.Find("PalmContact"),
                Rest = rest,
                FlatWorld = FlatHandWorldRotation(player, fingers, back),
                Fingers = CardDrawFingers(player),
                DeckShift = DeckShift(player),
                StartedAt = Time.time
            };

            // The Charge stack: this seat's own Charge slot, on the player's left.
            PlayerTableArea area = charged ? _table.GetAreaForPlayer(seat) : null;
            if (area != null)
            {
                motion.Charged = true;
                motion.StackSlot = area.ChargeSlot;
                motion.StackShift = StackShift(player, motion.StackSlot);
            }

            SetFingers(motion.Fingers, HandPoseId.DeckReach, leftHandReachDuration);

            _throws[seat] = motion;
            motion.Routine = StartCoroutine(ThrowRoutine(motion));
            return motion;
        }

        IEnumerator ThrowRoutine(ThrowMotion m)
        {
            // Anticipation: lean in while the hand reaches the deck, then rest on it.
            SetLean(m.Player, TowardTableCentre(m.Player), targetingLeanAngle, leftHandReachDuration);

            Vector3 from = m.Hand.localPosition;
            Quaternion fromRotation = m.Hand.localRotation;
            for (float elapsed = 0f; elapsed < leftHandReachDuration; elapsed += Time.deltaTime)
            {
                if (m.Hand == null) { Abandon(m); yield break; }

                float e = EaseOutCubic(elapsed / leftHandReachDuration);
                Quaternion flat = FlatLocal(m);
                m.Hand.localRotation = Quaternion.Slerp(fromRotation, flat, e);
                m.Hand.localPosition = Vector3.LerpUnclamped(from, DeckLocal(m, flat), e);
                yield return null;
            }

            // A Charged Attack takes a face-down card off the deck onto the stored Charge,
            // and the hand stays on the burning stack. Presentation only: no card is drawn.
            if (m.Charged && !m.Cancelled)
            {
                yield return PullProxyToStack(m);
                if (m.Hand == null) { Abandon(m); yield break; }
            }

            // Resting on the Draw Pile, or holding the Charge stack down, while the target
            // is chosen.
            SetFingers(m.Fingers, HandPoseId.DeckRest, DeckContactBlend);
            m.RestingSince = Time.time;
            bool onStack = m.Charged && m.Proxy != null;
            if (onStack) IgniteHand(m);

            while (true)
            {
                if (m.Hand == null) { Abandon(m); yield break; }

                Quaternion flat = FlatLocal(m);
                m.Hand.localRotation = flat;
                m.Hand.localPosition = onStack ? StackLocal(m, flat) : DeckLocal(m, flat);

                if (m.Cancelled) break;
                if (m.Confirmed && Time.time - m.RestingSince >= minimumDeckHold) break;

                if (!m.Confirmed && m.TargetChosen && Time.time - m.TargetChosenAt >= unconfirmedThrowTimeout)
                {
                    m.Cancelled = true;
                    break;
                }

                yield return null;
            }

            if (!m.Confirmed)
            {
                // Called off: the fire leaves the hand, the presentation card goes back onto
                // the deck it never really left, and the hand comes home.
                ExtinguishHand(m);
                RetireProxy(m);
                SetLean(m.Player, Vector3.zero, 0f, leftHandReturnDuration);
                yield return ReturnLeftHand(m);
                EndThrow(m);
                yield break;
            }

            // Throw: hidden while it travels, face up only once it lands.
            if (m.Charged) yield return ThrowChargePair(m);
            else yield return ThrowCard(m);
            RevealCard(m);

            // Read the card, then a dramatic hold before the shot or the Shield swap.
            float hold = resultReadDelay + (m.BecomesShield ? shieldAnticipationHold : attackAnticipationHold);
            for (float waited = 0f; waited < hold; waited += Time.deltaTime) yield return null;

            if (m.BecomesShield)
            {
                yield return HandOffToShield(m);
                Resolve(m);

                // The real Shield view, drawn from public state, takes over in this frame.
                DestroyCard(m);
                SetLean(m.Player, Vector3.zero, 0f, leftHandReturnDuration);
            }
            else
            {
                if (m.Shot) yield return FireHeldShot(m);
                Resolve(m);

                for (float waited = 0f; waited < landedCardLinger; waited += Time.deltaTime) yield return null;

                SetLean(m.Player, Vector3.zero, 0f, leftHandReturnDuration);
                yield return SlideToDiscard(m);
            }

            EndThrow(m);
        }

        IEnumerator ThrowCard(ThrowMotion m)
        {
            PlayerTableArea area = _table != null ? _table.GetAreaForPlayer(m.Target) : null;
            Transform anchor = area != null ? area.ActionRevealAnchor : null;

            m.Card = CreateLooseCard("ActionCard_Hidden");

            Vector3 start = _deck.TopCenter;
            Quaternion startRotation = _deck.transform.rotation;
            m.Card.transform.SetPositionAndRotation(start, startRotation);

            // Table size from the start, so it does not grow as it lands.
            if (anchor != null) m.Card.transform.localScale = anchor.lossyScale;

            // The fingers close on the card as it is lifted.
            SetFingers(m.Fingers, HandPoseId.CardHold, CardPickupBlend);

            if (anchor == null)
            {
                m.HandRoutine = StartCoroutine(ReturnLeftHand(m));
                yield break;
            }

            bool released = false;
            for (float elapsed = 0f; elapsed < cardThrowDuration; elapsed += Time.deltaTime)
            {
                float t = elapsed / cardThrowDuration;
                float e = Smooth(t);

                if (m.Card != null)
                    m.Card.transform.SetPositionAndRotation(ThrowPath(start, anchor.position, e),
                        Quaternion.Slerp(startRotation, anchor.rotation, e));

                if (!released && m.Hand != null)
                {
                    if (t < throwHandFollow)
                    {
                        // The flat hand lifts and carries the card, a touch behind it.
                        Vector3 carried = ThrowPath(start, anchor.position, Smooth(Mathf.Clamp01(t - handTrail)));
                        Quaternion flat = FlatLocal(m);
                        m.Hand.localRotation = flat;
                        m.Hand.localPosition = HandLocalForPalm(m.Hand, m.Palm, carried + m.DeckShift * (1f - Smooth(t / throwHandFollow)) + Vector3.up * palmClearance, flat);
                    }
                    else
                    {
                        // Let go: the card flies on, the fingers flick open and the hand heads home.
                        released = true;
                        m.Released = true;
                        SetFingers(m.Fingers, HandPoseId.CardRelease, CardReleaseBlend);
                        m.HandRoutine = StartCoroutine(ReturnLeftHand(m));
                    }
                }

                yield return null;
            }

            if (!released) m.HandRoutine = StartCoroutine(ReturnLeftHand(m));

            if (m.Card != null) m.Card.PlaceAt(anchor, false);
        }

        /// <summary>
        /// The public reveal point: the landed card shows its face to everyone. Both Charge
        /// cards of a Charged Attack turn up together and stop burning: the Charge is spent.
        /// </summary>
        void RevealCard(ThrowMotion m)
        {
            if (m.Card != null && m.Drawn.IsValid)
            {
                ExtinguishCard(m.Card);
                m.Card.Bind(m.Drawn, -1);
            }

            if (m.Partner != null && m.PartnerDrawn.IsValid)
            {
                ExtinguishCard(m.Partner);
                m.Partner.Bind(m.PartnerDrawn, -1);
            }

            Action reveal = m.OnReveal;
            m.OnReveal = null;
            if (reveal != null) reveal();
        }

        void Resolve(ThrowMotion m)
        {
            Action resolve = m.OnResolve;
            m.OnResolve = null;
            if (resolve != null) resolve();
        }

        /// <summary>Lets the locked weapon fire, and waits for the shot (the existing fire and hit).</summary>
        IEnumerator FireHeldShot(ThrowMotion m)
        {
            WeaponRig rig = m.Rig;
            if (rig == null)
            {
                // No weapon to fire with: the hit still shows.
                if (m.Damage > 0) PlayHit(m.Target, m.Player.transform.position, m.Damage, m.Seed);
                yield break;
            }

            rig.HoldFire = false;

            // A confirmed shot always goes off; this only guards against a weapon that vanished.
            for (float waited = 0f; WeaponLive(rig) && !rig.Fired && waited < unconfirmedLockTimeout + 1f; waited += Time.deltaTime)
                yield return null;
        }

        bool WeaponLive(WeaponRig rig)
        {
            WeaponRig current;
            return rig != null && _weapons.TryGetValue(rig.Seat, out current) && current == rig;
        }

        /// <summary>The revealed card slides from the reveal spot into the target's Shield slot.</summary>
        IEnumerator HandOffToShield(ThrowMotion m)
        {
            PlayerTableArea area = _table != null ? _table.GetAreaForPlayer(m.Target) : null;
            Transform slot = area != null ? area.HorizontalCardSlot : null;
            if (slot == null || m.Card == null) yield break;

            Transform card = m.Card.transform;
            Vector3 from = card.position;
            Quaternion fromRotation = card.rotation;

            // Lands turned sideways, exactly as the Shield lies, a hair above the old one.
            Vector3 to = slot.position + Vector3.up * CardFaceTop;
            Quaternion toRotation = slot.rotation * Quaternion.Euler(0f, 90f, 0f);

            for (float elapsed = 0f; elapsed < shieldHandoffDuration; elapsed += Time.deltaTime)
            {
                if (m.Card == null) yield break;

                float e = EaseInOutCubic(elapsed / shieldHandoffDuration);
                card.SetPositionAndRotation(Vector3.LerpUnclamped(from, to, e) + Vector3.up * (cardArcHeight * 0.5f * Mathf.Sin(e * Mathf.PI)),
                    Quaternion.Slerp(fromRotation, toRotation, e));
                yield return null;
            }

            if (m.Card != null) card.SetPositionAndRotation(to, toRotation);
        }

        /// <summary>
        /// The spent action card (both Charge cards of a Charged Attack) goes onto the
        /// discard pile, which public state already counts.
        /// </summary>
        IEnumerator SlideToDiscard(ThrowMotion m)
        {
            if (m.Card == null && m.Partner == null) yield break;

            Transform card = m.Card != null ? m.Card.transform : null;
            Transform partner = m.Partner != null ? m.Partner.transform : null;
            if (card != null) card.SetParent(null, true);
            if (partner != null) partner.SetParent(null, true);

            Pose cardFrom = card != null ? new Pose(card.position, card.rotation) : default;
            Pose partnerFrom = partner != null ? new Pose(partner.position, partner.rotation) : default;
            Vector3 to = (_discard != null ? _discard.transform.position : _deck.TopCenter) + Vector3.up * 0.02f;

            for (float elapsed = 0f; elapsed < discardSlideDuration; elapsed += Time.deltaTime)
            {
                if (m.Card == null && m.Partner == null) yield break;

                float e = EaseInOutCubic(elapsed / discardSlideDuration);
                if (m.Card != null) SlideStep(card, cardFrom, to, e);
                if (m.Partner != null) SlideStep(partner, partnerFrom, to + Vector3.up * 0.002f, e);
                yield return null;
            }

            DestroyCard(m);
        }

        void SlideStep(Transform card, Pose from, Vector3 to, float e)
        {
            Quaternion toRotation = _discard != null ? _discard.transform.rotation : from.rotation;
            card.SetPositionAndRotation(Vector3.LerpUnclamped(from.position, to, e) + Vector3.up * (cardArcHeight * Mathf.Sin(e * Mathf.PI)),
                Quaternion.Slerp(from.rotation, toRotation, e));
        }

        IEnumerator ReturnLeftHand(ThrowMotion m)
        {
            if (m.Hand == null) yield break;

            // After a throw the open release pose shows for a moment before the fingers
            // relax back to idle; otherwise they relax over the whole way home.
            float releaseHold = m.Released ? CardReleaseHold : 0f;
            bool relaxed = false;

            Vector3 from = m.Hand.localPosition;
            Quaternion fromRotation = m.Hand.localRotation;
            for (float elapsed = 0f; elapsed < leftHandReturnDuration; elapsed += Time.deltaTime)
            {
                if (m.Hand == null) yield break;

                if (!relaxed && elapsed >= releaseHold)
                {
                    relaxed = true;
                    if (m.Fingers != null) m.Fingers.ClearPose(HandPoseLayer.Action, Mathf.Max(0.05f, leftHandReturnDuration - releaseHold));
                }

                float e = EaseInOutCubic(elapsed / leftHandReturnDuration);
                m.Hand.localPosition = Vector3.LerpUnclamped(from, m.Rest.position, e);
                m.Hand.localRotation = Quaternion.Slerp(fromRotation, m.Rest.rotation, e);
                yield return null;
            }

            RestoreLeftHand(m);
        }

        // ------------------------------------------------------------------ Charged Attack

        /// <summary>
        /// From the deck, the flat left hand takes a face-down card and slides it onto the
        /// stored Charge card, where it lights up. The card is a plain card back made here:
        /// the deck view, its count and the authoritative deck are untouched.
        /// </summary>
        IEnumerator PullProxyToStack(ThrowMotion m)
        {
            Transform slot = m.StackSlot;
            if (slot == null) yield break;

            SetFingers(m.Fingers, HandPoseId.ChargeGrab, DeckContactBlend);
            for (float held = 0f; held < stackGrabHold; held += Time.deltaTime)
            {
                if (m.Hand == null || m.Cancelled) yield break;

                Quaternion flat = FlatLocal(m);
                m.Hand.localRotation = flat;
                m.Hand.localPosition = DeckLocal(m, flat);
                yield return null;
            }

            m.Proxy = CreateLooseCard("ChargeProxy_Hidden");

            Vector3 start = _deck.TopCenter;
            Quaternion startRotation = _deck.transform.rotation;
            Pose end = ProxyStackPose(slot);
            m.Proxy.transform.SetPositionAndRotation(start, startRotation);
            m.Proxy.transform.localScale = slot.lossyScale;

            SetFingers(m.Fingers, HandPoseId.ChargeCarry, DeckContactBlend);

            for (float elapsed = 0f; elapsed < cardPullDuration; elapsed += Time.deltaTime)
            {
                if (m.Hand == null || m.Proxy == null) yield break;

                float t = elapsed / cardPullDuration;
                float e = Smooth(t);
                m.Proxy.transform.SetPositionAndRotation(CardPath(start, end.position, e),
                    Quaternion.Slerp(startRotation, end.rotation, e));

                // The flat hand carries the card, a touch behind it, settling onto the stack.
                Vector3 carried = CardPath(start, end.position, Smooth(Mathf.Clamp01(t - handTrail)));
                Quaternion flat = FlatLocal(m);
                m.Hand.localRotation = flat;
                m.Hand.localPosition = HandLocalForPalm(m.Hand, m.Palm,
                    carried + m.DeckShift * (1f - e) + m.StackShift * e + Vector3.up * palmClearance, flat);

                yield return null;
            }

            if (m.Proxy == null) yield break;

            // Settled on the stored Charge, in the slot's space, so it stays put under the
            // hand whatever the public state redraws; then it burns like the stored card.
            m.Proxy.transform.SetParent(slot, false);
            m.Proxy.transform.localPosition = ProxyStackOffset;
            m.Proxy.transform.localRotation = Quaternion.Euler(0f, ProxyStackYaw, 0f);
            m.Proxy.transform.localScale = Vector3.one;
            StartFlame(m.Proxy, false);
        }

        /// <summary>
        /// Once the result is known: the left hand lifts off the stack and throws both Charge
        /// cards, still face down and burning, to land side by side in front of the target.
        /// The stack card becomes the second card's view; a stand-in takes the stored card's
        /// place in the air while the stored card itself hides in its slot.
        /// </summary>
        IEnumerator ThrowChargePair(ThrowMotion m)
        {
            PlayerTableArea own = _table != null ? _table.GetAreaForPlayer(m.Seat) : null;
            PlayerTableArea area = _table != null ? _table.GetAreaForPlayer(m.Target) : null;
            Transform anchor = area != null ? area.ActionRevealAnchor : null;
            Transform slot = m.StackSlot != null ? m.StackSlot : (own != null ? own.ChargeSlot : null);

            // The second card: the stack card when the hand pulled one (the local player, or
            // a bot or remote player once its result arrived), else a fresh one on the stack.
            m.Card = m.Proxy;
            m.Proxy = null;
            if (m.Card == null)
            {
                m.Card = CreateLooseCard("ChargeCard_Hidden");
                Pose top = slot != null ? ProxyStackPose(slot) : new Pose(_deck.TopCenter, _deck.transform.rotation);
                m.Card.transform.SetPositionAndRotation(top.position, top.rotation);
                if (slot != null) m.Card.transform.localScale = slot.lossyScale;
                StartFlame(m.Card, true);
            }
            m.Card.name = "ChargeCard_Hidden";

            // The first card: a stand-in exactly where the stored card lies.
            CardView stored = own != null ? own.ChargeView : null;
            Transform storedAt = stored != null ? stored.transform : slot;
            m.Partner = CreateLooseCard("ChargeCard_Hidden");
            if (storedAt != null)
            {
                m.Partner.transform.SetPositionAndRotation(storedAt.position, storedAt.rotation);
                m.Partner.transform.localScale = storedAt.lossyScale;
            }
            StartFlame(m.Partner, true);

            if (stored != null && stored.gameObject.activeSelf)
            {
                stored.gameObject.SetActive(false);
                m.HiddenStored = stored;
            }

            Transform second = m.Card.transform;
            Transform first = m.Partner.transform;
            Vector3 scale = second.lossyScale;
            second.SetParent(null, true);
            second.localScale = scale;

            SetFingers(m.Fingers, HandPoseId.CardHold, CardPickupBlend);

            if (anchor == null)
            {
                ExtinguishHand(m);
                m.HandRoutine = StartCoroutine(ReturnLeftHand(m));
                yield break;
            }

            // Card 1 lands on the shooter's left as they look at the landing spot, card 2 on
            // the right: read left to right from the shooter's seat, even for a neighbour.
            Vector3 sight = anchor.position - (m.Player != null ? m.Player.transform.position : anchor.position - anchor.forward);
            Vector3 sightRight = Vector3.Cross(Vector3.up, new Vector3(sight.x, 0f, sight.z));
            float side = Vector3.Dot(anchor.right, sightRight) < 0f ? -1f : 1f;
            Vector3 firstOffset = Vector3.right * (-side * PairHalfSpacing);
            Vector3 secondOffset = Vector3.right * (side * PairHalfSpacing);

            Pose firstFrom = new Pose(first.position, first.rotation);
            Pose secondFrom = new Pose(second.position, second.rotation);
            Vector3 middleFrom = Vector3.Lerp(firstFrom.position, secondFrom.position, 0.5f);

            bool released = false;
            for (float elapsed = 0f; elapsed < cardThrowDuration; elapsed += Time.deltaTime)
            {
                float t = elapsed / cardThrowDuration;
                float e = Smooth(t);

                Vector3 firstTo = anchor.TransformPoint(firstOffset);
                Vector3 secondTo = anchor.TransformPoint(secondOffset);

                if (m.Partner != null)
                    first.SetPositionAndRotation(ThrowPath(firstFrom.position, firstTo, e), Quaternion.Slerp(firstFrom.rotation, anchor.rotation, e));
                if (m.Card != null)
                    second.SetPositionAndRotation(ThrowPath(secondFrom.position, secondTo, e), Quaternion.Slerp(secondFrom.rotation, anchor.rotation, e));

                if (!released && m.Hand != null)
                {
                    if (t < throwHandFollow)
                    {
                        // The flat hand sweeps the pair off the stack, a touch behind it.
                        Vector3 middleTo = Vector3.Lerp(firstTo, secondTo, 0.5f);
                        Vector3 carried = ThrowPath(middleFrom, middleTo, Smooth(Mathf.Clamp01(t - handTrail)));
                        Quaternion flat = FlatLocal(m);
                        m.Hand.localRotation = flat;
                        m.Hand.localPosition = HandLocalForPalm(m.Hand, m.Palm,
                            carried + m.StackShift * (1f - Smooth(t / throwHandFollow)) + Vector3.up * palmClearance, flat);
                    }
                    else
                    {
                        // Let go: the fire stays with the cards, the fingers flick open and the hand heads home.
                        released = true;
                        m.Released = true;
                        ExtinguishHand(m);
                        SetFingers(m.Fingers, HandPoseId.CardRelease, CardReleaseBlend);
                        m.HandRoutine = StartCoroutine(ReturnLeftHand(m));
                    }
                }

                yield return null;
            }

            if (!released)
            {
                ExtinguishHand(m);
                m.HandRoutine = StartCoroutine(ReturnLeftHand(m));
            }

            // Side by side in front of the target, aligned with their table area.
            PlaceInPair(m.Partner, anchor, firstOffset);
            PlaceInPair(m.Card, anchor, secondOffset);
        }

        static void PlaceInPair(CardView card, Transform anchor, Vector3 offset)
        {
            if (card == null) return;

            card.PlaceAt(anchor, false);
            card.transform.localPosition = offset;
        }

        /// <summary>
        /// The Charge fire spreads onto the left hand resting on the stack: the hand itself
        /// burns, in the Charge fire's colours and rising noise, on its own surface only
        /// (see <see cref="ChargeHandFlame"/>). It follows every finger, never reaches the
        /// table, and goes when the hand lets go. The hand's materials and rig are only read.
        /// </summary>
        void IgniteHand(ThrowMotion m)
        {
            if (m.Hand == null || m.HandFlame != null) return;

            HandRig fingers = CardDrawFingers(m.Player);
            m.HandFlame = ChargeHandFlame.Ignite(fingers != null ? fingers.Skin : null);
        }

        static void ExtinguishHand(ThrowMotion m)
        {
            if (m.HandFlame != null) Destroy(m.HandFlame);
            m.HandFlame = null;
        }

        static void ExtinguishCard(CardView card)
        {
            Transform flame = card != null ? card.transform.Find(FlameName) : null;
            if (flame != null) Destroy(flame.gameObject);
        }

        /// <summary>A called-off stack card goes back onto the Draw Pile, unlit, and is removed there.</summary>
        void RetireProxy(ThrowMotion m)
        {
            CardView proxy = m.Proxy;
            m.Proxy = null;
            if (proxy == null) return;

            ExtinguishCard(proxy);
            proxy.transform.SetParent(null, true);
            _retiringProxies.Add(proxy.gameObject);
            StartCoroutine(SlideProxyHome(proxy));
        }

        IEnumerator SlideProxyHome(CardView proxy)
        {
            Transform card = proxy.transform;
            Vector3 from = card.position;
            Quaternion fromRotation = card.rotation;

            for (float elapsed = 0f; elapsed < proxyReturnDuration; elapsed += Time.deltaTime)
            {
                if (proxy == null) yield break;

                float e = EaseInOutCubic(elapsed / proxyReturnDuration);
                card.SetPositionAndRotation(CardPath(from, _deck.TopCenter, e), Quaternion.Slerp(fromRotation, _deck.transform.rotation, e));
                yield return null;
            }

            if (proxy == null) yield break;
            _retiringProxies.Remove(proxy.gameObject);
            Destroy(proxy.gameObject);
        }

        /// <summary>A temporary card back with no identity, no collider and no owner: presentation only.</summary>
        CardView CreateLooseCard(string name)
        {
            CardView card = Instantiate(_cardPrefab);
            card.ShowFaceDown(-1);
            card.name = name;

            // Presentation only: never a crosshair target and never in anyone's way.
            foreach (Collider collider in card.GetComponentsInChildren<Collider>()) collider.enabled = false;
            return card;
        }

        static Pose ProxyStackPose(Transform slot)
        {
            return new Pose(slot.TransformPoint(ProxyStackOffset), slot.rotation * Quaternion.Euler(0f, ProxyStackYaw, 0f));
        }

        /// <summary>Where the hand goes so its palm holds the two-card Charge stack down.</summary>
        Vector3 StackLocal(ThrowMotion m, Quaternion flat)
        {
            Vector3 top = m.StackSlot != null ? m.StackSlot.TransformPoint(new Vector3(ProxyStackOffset.x, StackTop, ProxyStackOffset.z)) : _deck.TopCenter;
            return HandLocalForPalm(m.Hand, m.Palm, top + m.StackShift + Vector3.up * palmClearance, flat);
        }

        /// <summary>The palm sits a little toward the player from the stack's centre, so the fingers cover the cards.</summary>
        Vector3 StackShift(PlayerCharacter player, Transform slot)
        {
            if (slot == null) return Vector3.zero;

            Vector3 back = player.transform.position - slot.position;
            back.y = 0f;
            return back.sqrMagnitude > 1e-6f ? back.normalized * stackPalmBack : Vector3.zero;
        }

        // ------------------------------------------------------------------ teardown

        /// <summary>
        /// Stops a sequence at once. Finishing still reveals and resolves it (an earlier
        /// action of the same seat overtaken by a new one); otherwise the callbacks are
        /// dropped (the whole table is being cleared).
        /// </summary>
        void StopThrow(ThrowMotion m, bool finish)
        {
            if (m.Routine != null) StopCoroutine(m.Routine);
            if (m.HandRoutine != null) StopCoroutine(m.HandRoutine);

            ExtinguishHand(m);
            RestoreLeftHand(m);
            DestroyCard(m);

            // A stored Charge card hidden for a throw that never resolved shows again; a
            // resolved one leaves with the Charge when the state catches up.
            if (!(finish && m.Confirmed)) ShowHiddenStored(m);

            if (finish && m.Confirmed)
            {
                if (m.OnReveal != null) RevealCard(m);
                if (WeaponLive(m.Rig)) m.Rig.HoldFire = false;
                Resolve(m);
            }

            m.OnReveal = null;
            m.OnResolve = null;

            if (finish) SetLean(m.Player, Vector3.zero, 0f, leftHandReturnDuration);

            ThrowMotion current;
            if (_throws.TryGetValue(m.Seat, out current) && current == m) _throws.Remove(m.Seat);
        }

        /// <summary>
        /// The hand vanished under a running sequence (its player was removed). A confirmed
        /// result is still revealed and resolved, so the caller is never left waiting.
        /// </summary>
        void Abandon(ThrowMotion m)
        {
            m.Routine = null;
            StopThrow(m, true);
        }

        void EndThrow(ThrowMotion m)
        {
            if (m.HandRoutine != null) StopCoroutine(m.HandRoutine);

            ExtinguishHand(m);
            RestoreLeftHand(m);
            DestroyCard(m);
            if (!m.Confirmed) ShowHiddenStored(m);

            ThrowMotion current;
            if (_throws.TryGetValue(m.Seat, out current) && current == m) _throws.Remove(m.Seat);
        }

        /// <summary>
        /// Gives up an unconfirmed anticipation so another can start from where the hand is
        /// now: no snap to rest. The fire leaves the hand and the presentation card goes
        /// back to the deck. Nothing was drawn, so nothing else needs undoing.
        /// </summary>
        void Handover(ThrowMotion m)
        {
            if (m.Routine != null) StopCoroutine(m.Routine);
            if (m.HandRoutine != null) StopCoroutine(m.HandRoutine);

            ExtinguishHand(m);
            RetireProxy(m);
            DestroyCard(m);
            ShowHiddenStored(m);

            ThrowMotion current;
            if (_throws.TryGetValue(m.Seat, out current) && current == m) _throws.Remove(m.Seat);
        }

        void ClearThrows()
        {
            foreach (ThrowMotion motion in new List<ThrowMotion>(_throws.Values)) StopThrow(motion, false);
            _throws.Clear();

            for (int i = 0; i < _retiringProxies.Count; i++)
                if (_retiringProxies[i] != null) Destroy(_retiringProxies[i]);
            _retiringProxies.Clear();
        }

        static void RestoreLeftHand(ThrowMotion m)
        {
            if (m.Fingers != null) m.Fingers.ClearPose(HandPoseLayer.Action, InterruptBlend);
            if (m.Hand == null) return;

            m.Hand.localPosition = m.Rest.position;
            m.Hand.localRotation = m.Rest.rotation;
        }

        /// <summary>Removes every presentation card of the sequence: the thrown card(s) and an unused stack card.</summary>
        static void DestroyCard(ThrowMotion m)
        {
            if (m.Card != null) Destroy(m.Card.gameObject);
            if (m.Partner != null) Destroy(m.Partner.gameObject);
            if (m.Proxy != null) Destroy(m.Proxy.gameObject);
            m.Card = null;
            m.Partner = null;
            m.Proxy = null;
        }

        static void ShowHiddenStored(ThrowMotion m)
        {
            if (m.HiddenStored != null) m.HiddenStored.gameObject.SetActive(true);
            m.HiddenStored = null;
        }

        // ------------------------------------------------------------------ geometry

        /// <summary>
        /// The flat hand rotation in the hand's parent space, read live: the shoulder leans
        /// with the body, and the hand must still lie flat on the deck.
        /// </summary>
        static Quaternion FlatLocal(ThrowMotion m)
        {
            Quaternion parent = m.Hand.parent != null ? m.Hand.parent.rotation : Quaternion.identity;
            return Quaternion.Inverse(parent) * m.FlatWorld;
        }

        /// <summary>Where the hand goes so its palm rests on top of the Draw Pile.</summary>
        Vector3 DeckLocal(ThrowMotion m, Quaternion flat)
        {
            return HandLocalForPalm(m.Hand, m.Palm, _deck.TopCenter + m.DeckShift + Vector3.up * palmClearance, flat);
        }

        Vector3 TowardTableCentre(PlayerCharacter player)
        {
            Vector3 toward = _deck.TopCenter - player.transform.position;
            toward.y = 0f;
            return toward.sqrMagnitude > 0.0001f ? toward : player.transform.forward;
        }

        Vector3 ThrowPath(Vector3 from, Vector3 to, float t)
        {
            return Vector3.LerpUnclamped(from, to, t) + Vector3.up * (throwArcHeight * Mathf.Sin(t * Mathf.PI));
        }
    }
}
