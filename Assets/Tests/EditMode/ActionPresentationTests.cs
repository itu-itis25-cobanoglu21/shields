using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Shields.Game;
using Shields.Online;
using UnityEditor;
using UnityEngine;

namespace Shields.Cards.Tests
{
    /// <summary>
    /// The gameplay presentation polish pass: the Charge card on each player's left, the
    /// second-Charge anticipation never drawing early, and the centre result comparison
    /// (Attack → Shield, Charge + Charge → Shield, new Shield ↻ old Shield) reading only
    /// the authoritative result.
    ///
    /// The presentation MonoBehaviours live in Assembly-CSharp, which tests cannot
    /// reference: the table area prefab is inspected in isolation through reflection, and
    /// the presenter is checked structurally.
    /// </summary>
    public class ActionPresentationTests
    {
        const string TableAreaPrefab = "Assets/Prefabs/PlayerTableArea.prefab";

        // ================================================================ helpers

        static PlayingCard Take(CardDeck deck, CardRank rank)
        {
            PlayingCard card;
            Assert.IsTrue(deck.TryTakeFromDrawPile((int)rank, out card), "No {0} left to arrange.", rank);
            return card;
        }

        static PlayerSetupState Seat(CardDeck deck, int index, CardRank left, CardRank right, CardRank shield)
        {
            List<PlayingCard> cards = new List<PlayingCard> { Take(deck, left), Take(deck, right), Take(deck, shield) };
            PlayerSetupState seat = new PlayerSetupState(index, index != 0, cards);
            seat.SelectShieldAt(2);
            return seat;
        }

        /// <summary>Arranges the next draws. drawOrder[0] is drawn first.</summary>
        static List<PlayingCard> Stack(CardDeck deck, params CardRank[] drawOrder)
        {
            List<PlayingCard> stacked = new List<PlayingCard>();
            for (int i = drawOrder.Length - 1; i >= 0; i--)
            {
                CardRank rank = drawOrder[i];
                PlayingCard card = deck.DrawPile.First(c => c.Rank == rank && !stacked.Contains(c));
                deck.MoveToTopOfDrawPile(card);
                stacked.Add(card);
            }

            stacked.Reverse();
            return stacked;
        }

        /// <summary>P0 2+3 Shield 4, P1 King+Jack (24) Shield 5, P2 6+7 Shield 8. Player 0 starts.</summary>
        static ShieldsMatch Table(CardDeck deck)
        {
            return new ShieldsMatch(deck, new[]
            {
                Seat(deck, 0, CardRank.Two, CardRank.Three, CardRank.Four),
                Seat(deck, 1, CardRank.King, CardRank.Jack, CardRank.Five),
                Seat(deck, 2, CardRank.Six, CardRank.Seven, CardRank.Eight)
            }, 0);
        }

        static TurnActionResult Act(ShieldsMatch match, TurnActionRequest request)
        {
            TurnActionResult result = match.Submit(request);
            Assert.IsTrue(result.Accepted, "{0} was rejected: {1}", request, result.Rejection);
            return result;
        }

        /// <summary>Player 0 stores a Charge; players 1 and 2 store theirs. Player 0 is current again.</summary>
        static ShieldsMatch ChargedTable(CardDeck deck, out PlayingCard storedCharge, CardRank storedRank = CardRank.Seven)
        {
            ShieldsMatch match = Table(deck);
            // Every draw arranged: player 0's Charge, then aces for players 1 and 2.
            storedCharge = Stack(deck, storedRank, CardRank.Ace, CardRank.Ace)[0];
            Act(match, TurnActionRequest.Charge(0));
            Act(match, TurnActionRequest.Charge(1));
            Act(match, TurnActionRequest.Charge(2));
            Assert.AreEqual(0, match.CurrentPlayerIndex);
            Assert.IsTrue(match.Players[0].HasCharge);
            return match;
        }

        static PublicCard ShieldOf(ShieldsMatch match, int seat)
        {
            return PublicCard.From(match.Players[seat].ShieldCard);
        }

        static PublicActionResult Public(TurnActionResult result)
        {
            return PublicStateBuilder.BuildActionResult(result);
        }

        // ================================================================ Charge on the left

        [Test]
        public void ChargeSlot_DefaultIsOnThePlayersLeft()
        {
            Type area = Type.GetType("Shields.Table.PlayerTableArea, Assembly-CSharp");
            Assert.IsNotNull(area, "PlayerTableArea type missing");

            FieldInfo field = area.GetField("ChargeSlotLocalPosition", BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(field, "PlayerTableArea.ChargeSlotLocalPosition missing");

            // Area frame: +Z toward the table centre, +X the seated player's right.
            Vector3 local = (Vector3)field.GetValue(null);
            Assert.Less(local.x, 0f, "The stored Charge must sit on the player's LEFT.");
            Assert.Greater(local.z, 0f, "The stored Charge stays beside the Shield, toward the table centre.");
        }

        [Test]
        public void ChargeSlot_IsOnTheOwnersLeftAtEverySeatOrientation()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(TableAreaPrefab);
            try
            {
                Component area = root.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "PlayerTableArea");
                Assert.IsNotNull(area, "PlayerTableArea component missing on " + TableAreaPrefab);

                Transform slot = (Transform)area.GetType().GetProperty("ChargeSlot").GetValue(area);
                Transform healthLeft = (Transform)area.GetType().GetProperty("VerticalCardSlotLeft").GetValue(area);
                Assert.IsNotNull(slot);
                Assert.IsNotNull(healthLeft);

                // Every seat orientation (3 to 8 players): the slot follows the owner's own
                // left, the same side as their left Health card, never a world-space side.
                for (float yaw = 0f; yaw < 360f; yaw += 45f)
                {
                    root.transform.SetPositionAndRotation(new Vector3(1.3f, 0.8f, -0.4f), Quaternion.Euler(0f, yaw, 0f));
                    root.transform.localScale = Vector3.one * 1.5f;

                    Vector3 ownersRight = root.transform.right;
                    float side = Vector3.Dot(slot.position - root.transform.position, ownersRight);
                    float healthSide = Vector3.Dot(healthLeft.position - root.transform.position, ownersRight);

                    Assert.Less(side, 0f, "Charge slot not on the owner's left at yaw {0}", yaw);
                    Assert.AreEqual(Math.Sign(healthSide), Math.Sign(side), "Charge slot and left Health card on different sides at yaw {0}", yaw);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // ================================================================ target before draw

        [Test]
        public void SecondCharge_NothingIsDrawnUntilAValidTargetIsChosen()
        {
            CardDeck deck = new CardDeck(1);
            PlayingCard stored;
            ShieldsMatch match = ChargedTable(deck, out stored);
            PlayingCard second = Stack(deck, CardRank.Ten)[0];

            int draw = deck.DrawCount;
            PublicMatchSnapshot before = PublicStateBuilder.BuildMatchSnapshot(match, 1, OnlineMatchPhase.Playing);

            // Choosing Charge again only enters targeting: a request without a target, or at
            // oneself, draws nothing and leaves the public state exactly as it was.
            Assert.IsFalse(match.Submit(TurnActionRequest.Charge(0)).Accepted);
            Assert.IsFalse(match.Submit(TurnActionRequest.Charge(0, 0)).Accepted);
            Assert.AreEqual(draw, deck.DrawCount, "No card may be drawn before a valid target.");

            PublicMatchSnapshot still = PublicStateBuilder.BuildMatchSnapshot(match, 2, OnlineMatchPhase.Playing);
            Assert.AreEqual(before.RemainingDrawCount, still.RemainingDrawCount);
            Assert.IsTrue(still.Players[0].HasCharge);

            // A valid target: exactly one card is drawn, the one that was next all along.
            TurnActionResult result = Act(match, TurnActionRequest.Charge(0, 1));
            Assert.AreEqual(draw - 1, deck.DrawCount);
            Assert.IsTrue(result.IsChargedAttack);
            Assert.AreEqual(stored, result.RevealedCards[0]);
            Assert.AreEqual(second, result.RevealedCards[1]);
        }

        [Test]
        public void Presenter_HoldsNoAuthoritativeMatchOrDeck()
        {
            // The second-Charge stack card, the hand fire and every cleanup live in the
            // action presenter; it must have no way to reach the engine, so presentation can
            // never draw, reorder or count a card.
            Type presenter = Type.GetType("Shields.Match.PlayerActionPresenter, Assembly-CSharp");
            Assert.IsNotNull(presenter, "PlayerActionPresenter type missing");

            Type[] forbidden = { typeof(ShieldsMatch), typeof(CardDeck), typeof(MatchSetup), typeof(MatchPlayerState) };
            foreach (FieldInfo field in presenter.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                foreach (Type type in forbidden)
                    Assert.IsFalse(type.IsAssignableFrom(field.FieldType), "PlayerActionPresenter.{0} holds a {1}", field.Name, type.Name);
        }

        // ================================================================ result comparison

        [Test]
        public void Attack_ComparesTheAttackCardWithTheTargetsShield()
        {
            CardDeck deck = new CardDeck(1);
            ShieldsMatch match = Table(deck);
            PlayingCard attack = Stack(deck, CardRank.Queen)[0];
            PublicCard shield = ShieldOf(match, 1);

            PublicActionResult result = Public(Act(match, TurnActionRequest.Attack(0, 1)));
            ActionResultComparison c = ActionResultComparison.From(result, shield);

            Assert.AreEqual(ResultComparisonKind.Attack, c.Kind);
            Assert.AreEqual(1, c.LeadCount);
            Assert.AreEqual(attack.CardId, c.LeadCards[0].CardId);
            Assert.IsTrue(c.HasVersus);
            Assert.AreEqual(shield.CardId, c.Versus.CardId);
            Assert.AreEqual(7, c.Damage);
            Assert.AreEqual("7 DAMAGE", c.Outcome);
        }

        [Test]
        public void Attack_BlockedReadsBlocked()
        {
            CardDeck deck = new CardDeck(1);
            ShieldsMatch match = Table(deck);
            Stack(deck, CardRank.Three);

            PublicActionResult result = Public(Act(match, TurnActionRequest.Attack(0, 1)));
            ActionResultComparison c = ActionResultComparison.From(result, ShieldOf(match, 1));

            Assert.AreEqual(0, c.Damage);
            Assert.AreEqual("BLOCKED", c.Outcome);
        }

        [Test]
        public void ChargedAttack_ComparesBothChargeCardsWithTheTargetsShield()
        {
            CardDeck deck = new CardDeck(1);
            PlayingCard stored;
            ShieldsMatch match = ChargedTable(deck, out stored);
            PlayingCard second = Stack(deck, CardRank.Ten)[0];
            PublicCard shield = ShieldOf(match, 1);

            PublicActionResult result = Public(Act(match, TurnActionRequest.Charge(0, 1)));
            ActionResultComparison c = ActionResultComparison.From(result, shield);

            Assert.AreEqual(ResultComparisonKind.ChargedAttack, c.Kind);
            Assert.AreEqual(2, c.LeadCount);
            Assert.AreEqual(stored.CardId, c.LeadCards[0].CardId);
            Assert.AreEqual(second.CardId, c.LeadCards[1].CardId);
            Assert.AreEqual(shield.CardId, c.Versus.CardId);
            Assert.AreEqual(result.Damage, c.Damage);
            Assert.AreEqual(12, c.Damage);
            Assert.AreEqual("12 DAMAGE", c.Outcome);
        }

        [Test]
        public void ChargedAttack_LethalReadsOnlyTheDamage()
        {
            CardDeck deck = new CardDeck(1);
            PlayingCard stored;
            ShieldsMatch match = ChargedTable(deck, out stored, CardRank.King);
            Stack(deck, CardRank.King);
            PublicCard shield = ShieldOf(match, 2);

            // P2: 6 + 7 = 13 Health, Shield 8. King + King = 26: 18 damage, lethal.
            PublicActionResult result = Public(Act(match, TurnActionRequest.Charge(0, 2)));
            ActionResultComparison c = ActionResultComparison.From(result, shield);

            Assert.IsTrue(result.TargetEliminated);
            Assert.AreEqual(18, c.Damage);
            Assert.AreEqual("18 DAMAGE", c.Outcome, "A lethal hit names no elimination: death has its own presentation.");
            Assert.AreEqual(shield.CardId, c.Versus.CardId, "The Shield shown is the one the attack met, from before the action.");
        }

        [Test]
        public void Outcome_UsesThePublishedDamageNeverARecomputation()
        {
            // Numbers that do not add up on purpose: the display must say what the host said.
            PublicActionResult result = new PublicActionResult
            {
                Accepted = true,
                ActorIndex = 0,
                ActionTypeCode = (byte)TurnActionType.Attack,
                TargetIndex = 1,
                RevealedCards = new[] { PublicCard.From(new PlayingCard(20, 0, CardSuit.Hearts, CardRank.Seven)) },
                AttackPower = 7,
                TargetShieldValue = 5,
                Damage = 9,
                TargetEliminated = true,
                OldShieldCard = PublicCard.None,
                NewShieldCard = PublicCard.None
            };

            ActionResultComparison c = ActionResultComparison.From(result, PublicCard.None);

            Assert.AreEqual(9, c.Damage);
            Assert.AreEqual("9 DAMAGE", c.Outcome);
            Assert.IsFalse(c.HasVersus, "An unknown Shield is not shown as a fake card.");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Outcome_NeverNamesAnElimination(bool lethal)
        {
            foreach (short damage in new short[] { 0, 1, 18 })
            {
                PublicActionResult result = new PublicActionResult
                {
                    Accepted = true,
                    ActionTypeCode = (byte)TurnActionType.Attack,
                    TargetIndex = 1,
                    RevealedCards = new[] { PublicCard.From(new PlayingCard(20, 0, CardSuit.Hearts, CardRank.Seven)) },
                    Damage = damage,
                    TargetEliminated = lethal && damage > 0
                };

                string line = ActionResultComparison.OutcomeLine(result);
                Assert.AreEqual(damage > 0 ? damage + " DAMAGE" : "BLOCKED", line);
                StringAssert.DoesNotContain("ELIMINATED", line);
            }
        }

        // ================================================================ actor's screen copy

        static PublicActionResult AttackBy(int actor, int target)
        {
            return new PublicActionResult
            {
                Accepted = true,
                ActorIndex = (byte)actor,
                ActionTypeCode = (byte)TurnActionType.Attack,
                TargetIndex = (sbyte)target,
                RevealedCards = new[] { PublicCard.From(new PlayingCard(20, 0, CardSuit.Hearts, CardRank.Seven)) },
                Damage = 2
            };
        }

        [Test]
        public void ActorScreen_TheLocalActingSeatGetsTheScreenCopy()
        {
            Assert.IsTrue(ActionResultComparison.ShowsOnActorScreen(AttackBy(3, 1), 3));
        }

        [Test]
        public void ActorScreen_OtherLocalSeatsAndSpectatorsDoNot()
        {
            PublicActionResult result = AttackBy(3, 1);

            Assert.IsFalse(ActionResultComparison.ShowsOnActorScreen(result, 1), "The target is not the actor.");
            Assert.IsFalse(ActionResultComparison.ShowsOnActorScreen(result, 0), "A bystander is not the actor.");
            Assert.IsFalse(ActionResultComparison.ShowsOnActorScreen(result, -1), "No seat (spectator) never gets it.");

            result.Accepted = false;
            Assert.IsFalse(ActionResultComparison.ShowsOnActorScreen(result, 3), "A refused move shows nothing.");
        }

        [Test]
        public void TableReadout_EveryoneButTheActorSeesIt_NeverBoth()
        {
            PublicActionResult result = AttackBy(3, 1);

            // The actor: on screen only. Everyone else (target, bystander, spectator): table only.
            foreach (int seat in new[] { 3, 1, 0, -1 })
            {
                bool screen = ActionResultComparison.ShowsOnActorScreen(result, seat);
                bool table = ActionResultComparison.ShowsOnTable(result, seat);
                Assert.AreNotEqual(screen, table, "Seat {0} must see exactly one form.", seat);
                Assert.AreEqual(seat == 3, screen);
            }

            result.Accepted = false;
            Assert.IsFalse(ActionResultComparison.ShowsOnTable(result, 0), "A refused move shows nothing.");
        }

        [Test]
        public void ActorScreen_IsFedByTheSameComparisonAsTheCentreReadout()
        {
            // One Show call takes the one comparison and a flag: the screen copy cannot be
            // given different cards or damage than the centre readout.
            Type display = Type.GetType("Shields.Match.ActionResultDisplay, Assembly-CSharp");
            Assert.IsNotNull(display, "ActionResultDisplay type missing");

            MethodInfo[] takingData = display.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(m => m.GetParameters().Any(p => p.ParameterType == typeof(ActionResultComparison) || p.ParameterType == typeof(PublicActionResult)))
                .ToArray();

            Assert.AreEqual(1, takingData.Length, "Only one entry point may take result data.");
            Assert.AreEqual("Show", takingData[0].Name);
            Assert.AreEqual(1, takingData[0].GetParameters().Count(p => p.ParameterType == typeof(ActionResultComparison)));
            Assert.IsTrue(takingData[0].GetParameters().Any(p => p.ParameterType == typeof(bool) && p.Name == "onActorScreen"));
        }

        // ================================================================ hands and highlight

        [Test]
        public void CardDraws_UseTheLeftHand()
        {
            Type presenter = Type.GetType("Shields.Match.PlayerActionPresenter, Assembly-CSharp");
            Assert.IsNotNull(presenter, "PlayerActionPresenter type missing");
            MethodInfo drawHand = presenter.GetMethod("CardDrawHand", BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(drawHand, "PlayerActionPresenter.CardDrawHand missing");

            GameObject root = PrefabUtility.LoadPrefabContents("Assets/Prefabs/PlayerCharacter.prefab");
            try
            {
                Component player = root.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "PlayerCharacter");
                Assert.IsNotNull(player, "PlayerCharacter component missing");

                Transform left = (Transform)player.GetType().GetProperty("LeftHandAnchor").GetValue(player);
                Transform right = (Transform)player.GetType().GetProperty("RightHandAnchor").GetValue(player);
                Transform draws = (Transform)drawHand.Invoke(null, new object[] { player });

                Assert.IsNotNull(left);
                Assert.AreSame(left, draws, "Every card draw (first Charge, Attack, Replace Shield, Charged Attack) uses the LEFT hand.");
                Assert.AreNotSame(right, draws, "The right hand is the weapon's.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        [Test]
        public void DealtCards_DoNotOverlapBeforeTheShieldIsChosen()
        {
            const float cardWidth = 0.063f, cardLength = 0.088f;

            GameObject area = PrefabUtility.LoadPrefabContents(TableAreaPrefab);
            try
            {
                Component component = area.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "PlayerTableArea");
                Assert.IsNotNull(component);
                Vector3 offset = (Vector3)component.GetType().GetMethod("DealtFrontOffset").Invoke(component, null);

                Transform left = area.transform.Find("VerticalCardSlotLeft");
                Transform right = area.transform.Find("VerticalCardSlotRight");
                Transform front = area.transform.Find("HorizontalCardSlot");

                // All three portrait while dealt: the two Health cards side by side, the third
                // in front of them, each with a clear gap (the dealt front card sits at slot + offset).
                Vector3[] centres = { left.localPosition, right.localPosition, front.localPosition + offset };
                for (int a = 0; a < centres.Length; a++)
                    for (int b = a + 1; b < centres.Length; b++)
                    {
                        bool apartX = Mathf.Abs(centres[a].x - centres[b].x) >= cardWidth;
                        bool apartZ = Mathf.Abs(centres[a].z - centres[b].z) >= cardLength;
                        Assert.IsTrue(apartX || apartZ, "Dealt cards {0} and {1} overlap.", a, b);
                    }

                Assert.GreaterOrEqual(centres[2].z - centres[0].z, cardLength + 0.005f, "The front dealt card needs a visible gap.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(area);
            }
        }

        [Test]
        public void HandFire_IsTheChargeFireShellOnTheHandOnly()
        {
            // The hand burns through its own shell material, loaded from Resources so builds
            // carry it; it is never the hand's own material.
            Material shell = Resources.Load<Material>("ChargeHandFlameShell");
            Assert.IsNotNull(shell, "Resources/ChargeHandFlameShell material missing");
            Assert.AreEqual("Shields/Charge Hand Flame Shell", shell.shader.name);

            Material card = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/VFX/ChargeFlame/M_ChargeCardFlameVolume.mat");
            Assert.IsNotNull(card);
            Assert.AreEqual(card.GetColor("_CoreColor"), shell.GetColor("_CoreColor"), "Same fire colours as the Charge cards.");
            Assert.AreEqual(card.GetColor("_FlameColor"), shell.GetColor("_FlameColor"));
            Assert.AreEqual(card.GetColor("_TipColor"), shell.GetColor("_TipColor"));
        }

        [Test]
        public void CardHighlight_HugsTheCardAndNeighboursDoNotOverlap()
        {
            const float cardWidth = 0.063f, cardHeight = 0.088f;

            GameObject card = PrefabUtility.LoadPrefabContents("Assets/Prefabs/CardView.prefab");
            GameObject area = PrefabUtility.LoadPrefabContents(TableAreaPrefab);
            try
            {
                Transform highlight = card.transform.Find("Highlight");
                Assert.IsNotNull(highlight, "CardView/Highlight missing");
                Vector3 size = highlight.localScale;

                // Visible around the card, by a small margin only.
                Assert.Greater(size.x, cardWidth);
                Assert.Greater(size.z, cardHeight);
                Assert.LessOrEqual((size.x - cardWidth) * 0.5f, 0.0025f, "Highlight sticks out too far sideways.");
                Assert.LessOrEqual((size.z - cardHeight) * 0.5f, 0.0025f, "Highlight sticks out too far lengthways.");

                // The two Health cards sit side by side: their outlines must not touch.
                Transform left = area.transform.Find("VerticalCardSlotLeft");
                Transform right = area.transform.Find("VerticalCardSlotRight");
                Assert.IsNotNull(left);
                Assert.IsNotNull(right);
                float spacing = Mathf.Abs(right.localPosition.x - left.localPosition.x);
                Assert.Less(size.x, spacing, "Neighbouring card highlights overlap.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(card);
                PrefabUtility.UnloadPrefabContents(area);
            }
        }

        [Test]
        public void ReplaceShield_ComparesTheNewShieldWithTheOldOne()
        {
            CardDeck deck = new CardDeck(1);
            ShieldsMatch match = Table(deck);
            PlayingCard drawn = Stack(deck, CardRank.Two)[0];
            PublicCard old = ShieldOf(match, 1);

            PublicActionResult result = Public(Act(match, TurnActionRequest.ReplaceShield(0, 1)));
            ActionResultComparison c = ActionResultComparison.From(result, PublicCard.None);

            Assert.AreEqual(ResultComparisonKind.ReplaceShield, c.Kind);
            Assert.AreEqual(1, c.LeadCount);
            Assert.AreEqual(drawn.CardId, c.LeadCards[0].CardId, "The new Shield is on the left.");
            Assert.IsTrue(c.HasVersus);
            Assert.AreEqual(old.CardId, c.Versus.CardId, "The replaced Shield is on the right.");
            Assert.AreEqual(string.Empty, c.Outcome);
        }

        [Test]
        public void ReplaceShield_WithoutAnOldShieldShowsOnlyTheNewOne()
        {
            PublicActionResult result = new PublicActionResult
            {
                Accepted = true,
                ActorIndex = 0,
                ActionTypeCode = (byte)TurnActionType.ReplaceShield,
                TargetIndex = 0,
                RevealedCards = new[] { PublicCard.From(new PlayingCard(8, 0, CardSuit.Clubs, CardRank.Nine)) },
                OldShieldCard = PublicCard.None,
                NewShieldCard = PublicCard.From(new PlayingCard(8, 0, CardSuit.Clubs, CardRank.Nine))
            };

            ActionResultComparison c = ActionResultComparison.From(result, PublicCard.None);

            Assert.AreEqual(ResultComparisonKind.ReplaceShield, c.Kind);
            Assert.AreEqual(1, c.LeadCount);
            Assert.IsFalse(c.HasVersus);
        }

        [Test]
        public void FirstCharge_ShowsNoComparisonAtAll()
        {
            CardDeck deck = new CardDeck(1);
            ShieldsMatch match = Table(deck);

            PublicActionResult result = Public(Act(match, TurnActionRequest.Charge(0)));
            ActionResultComparison c = ActionResultComparison.From(result, ShieldOf(match, 1));

            Assert.IsFalse(c.IsValid);
            Assert.AreEqual(0, c.LeadCount, "A hidden Charge card is never shown.");
        }
    }
}
