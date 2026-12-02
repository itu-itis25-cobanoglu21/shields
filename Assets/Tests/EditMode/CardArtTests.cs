using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Shields.Cards.Tests
{
    /// <summary>
    /// The final card deck artwork: every one of the 52 cards resolves to its own supplied
    /// file, the single card back is shared, a face-down card never carries face artwork,
    /// and the discard pile shows the tinted card back, never a card face.
    ///
    /// The presentation types live in Assembly-CSharp, which tests cannot reference, so the
    /// real assets are inspected through SerializedObject and the real CardView methods are
    /// called by reflection on the prefab loaded in isolation.
    /// </summary>
    public class CardArtTests
    {
        const string LibraryPath = "Assets/Art/Cards/CardVisualLibrary.asset";
        const string CardViewPrefab = "Assets/Prefabs/CardView.prefab";
        const string BackMaterial = "Assets/Art/Cards/Card_Back.mat";
        const string GameScene = "Assets/Scenes/GameScene.unity";
        const string BackFile = "Assets/cards_png/BACK.png";

        static readonly int BaseMap = Shader.PropertyToID("_BaseMap");

        /// <summary>The supplied naming, written out independently of the builder: S_NN_R.png.</summary>
        static string ExpectedFile(CardSuit suit, CardRank rank)
        {
            string letter = suit.ToString().Substring(0, 1);
            int n = (int)rank;
            string name;
            switch (rank)
            {
                case CardRank.Ace: name = "A"; break;
                case CardRank.Jack: name = "J"; break;
                case CardRank.Queen: name = "Q"; break;
                case CardRank.King: name = "K"; break;
                default: name = n.ToString(); break;
            }
            return string.Format("Assets/cards_png/{0}_{1:00}_{2}.png", letter, n, name);
        }

        static ScriptableObject Library()
        {
            var library = AssetDatabase.LoadAssetAtPath<ScriptableObject>(LibraryPath);
            Assert.IsNotNull(library, "CardVisualLibrary asset missing at " + LibraryPath);
            return library;
        }

        static Texture2D Front(ScriptableObject library, PlayingCard card)
        {
            MethodInfo front = library.GetType().GetMethod("Front", new[] { typeof(PlayingCard) });
            Assert.IsNotNull(front, "CardVisualLibrary.Front(PlayingCard) missing");
            return (Texture2D)front.Invoke(library, new object[] { card });
        }

        static Texture2D Back(ScriptableObject library)
        {
            return (Texture2D)library.GetType().GetProperty("Back").GetValue(library);
        }

        static IEnumerable<PlayingCard> AllCards()
        {
            int id = 0;
            foreach (CardSuit suit in Enum.GetValues(typeof(CardSuit)))
                foreach (CardRank rank in Enum.GetValues(typeof(CardRank)))
                    yield return new PlayingCard(id++, 0, suit, rank);
        }

        // ------------------------------------------------------------------ catalog

        [Test]
        public void All52Cards_ResolveToTheirOwnSuppliedFile()
        {
            ScriptableObject library = Library();
            var seen = new HashSet<Texture2D>();
            int count = 0;

            foreach (PlayingCard card in AllCards())
            {
                Texture2D tex = Front(library, card);
                Assert.IsNotNull(tex, "no front for " + card);
                Assert.AreEqual(ExpectedFile(card.Suit, card.Rank), AssetDatabase.GetAssetPath(tex), "wrong art for " + card);
                Assert.IsTrue(seen.Add(tex), "artwork reused for " + card);
                count++;
            }

            Assert.AreEqual(52, count);
        }

        [Test]
        public void SpotChecks_AcesTensAndCourtCards()
        {
            ScriptableObject library = Library();
            Assert.AreEqual("C_01_A", Front(library, new PlayingCard(0, 0, CardSuit.Clubs, CardRank.Ace)).name);
            Assert.AreEqual("D_01_A", Front(library, new PlayingCard(1, 0, CardSuit.Diamonds, CardRank.Ace)).name);
            Assert.AreEqual("H_01_A", Front(library, new PlayingCard(2, 0, CardSuit.Hearts, CardRank.Ace)).name);
            Assert.AreEqual("S_01_A", Front(library, new PlayingCard(3, 0, CardSuit.Spades, CardRank.Ace)).name);
            Assert.AreEqual("H_10_10", Front(library, new PlayingCard(4, 0, CardSuit.Hearts, CardRank.Ten)).name);
            Assert.AreEqual("S_10_10", Front(library, new PlayingCard(5, 0, CardSuit.Spades, CardRank.Ten)).name);
            Assert.AreEqual("C_11_J", Front(library, new PlayingCard(6, 0, CardSuit.Clubs, CardRank.Jack)).name);
            Assert.AreEqual("D_12_Q", Front(library, new PlayingCard(7, 0, CardSuit.Diamonds, CardRank.Queen)).name);
            Assert.AreEqual("S_13_K", Front(library, new PlayingCard(8, 0, CardSuit.Spades, CardRank.King)).name);
            Assert.AreEqual("D_07_7", Front(library, new PlayingCard(9, 1, CardSuit.Diamonds, CardRank.Seven)).name,
                "a second-deck copy maps to the same artwork");
        }

        [Test]
        public void NoCard_HasNoFrontArtwork()
        {
            Assert.IsNull(Front(Library(), PlayingCard.Nothing));
        }

        [Test]
        public void CardBack_IsTheSuppliedBack_AndTheSharedBackMaterialUsesIt()
        {
            ScriptableObject library = Library();
            Texture2D back = Back(library);
            Assert.IsNotNull(back, "card back missing");
            Assert.AreEqual(BackFile, AssetDatabase.GetAssetPath(back));

            foreach (PlayingCard card in AllCards()) Assert.AreNotEqual(back, Front(library, card));

            Material material = AssetDatabase.LoadAssetAtPath<Material>(BackMaterial);
            Assert.IsNotNull(material, "shared card-back material missing");
            Assert.AreEqual(back, material.GetTexture(BaseMap));
        }

        [Test]
        public void SuppliedArtwork_IsAllOneSizeWithTheCardProportions()
        {
            var paths = new List<string> { BackFile };
            foreach (PlayingCard card in AllCards()) paths.Add(ExpectedFile(card.Suit, card.Rank));

            foreach (string path in paths)
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                Assert.IsNotNull(importer, path);
                int w, h;
                importer.GetSourceTextureWidthAndHeight(out w, out h);
                Assert.AreEqual(630, w, path);
                Assert.AreEqual(880, h, path);
                Assert.AreEqual(63f / 88f, (float)w / h, 1e-4f, path);
            }
        }

        // ------------------------------------------------------------------ CardView

        static void WithCardView(Action<Component, Renderer, Renderer> test)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(CardViewPrefab);
            try
            {
                Component view = root.GetComponent("CardView");
                Assert.IsNotNull(view, "CardView component missing");

                Transform front = root.transform.Find("Visual/FrontVisual");
                Transform back = root.transform.Find("Visual/BackVisual");
                Assert.IsNotNull(front, "Visual/FrontVisual missing");
                Assert.IsNotNull(back, "Visual/BackVisual missing");

                test(view, front.GetComponent<Renderer>(), back.GetComponent<Renderer>());
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static void Call(Component view, string method, params object[] args)
        {
            MethodInfo m = view.GetType().GetMethod(method);
            Assert.IsNotNull(m, "CardView." + method + " missing");
            m.Invoke(view, args);
        }

        static Texture FrontTexture(Renderer front)
        {
            var block = new MaterialPropertyBlock();
            front.GetPropertyBlock(block);
            return block.isEmpty ? null : block.GetTexture(BaseMap);
        }

        static bool FacesUp(Renderer r)
        {
            return Vector3.Dot(r.transform.up, Vector3.up) > 0.99f;
        }

        [Test]
        public void CardView_FaceUp_ShowsTheCardsOwnArtworkOnTop()
        {
            var card = new PlayingCard(12, 0, CardSuit.Hearts, CardRank.Queen);
            Texture2D expected = Front(Library(), card);

            WithCardView((view, front, back) =>
            {
                Call(view, "Bind", card, 0);

                Assert.IsTrue(front.enabled);
                Assert.AreEqual(expected, FrontTexture(front));
                Assert.IsTrue(FacesUp(front), "the front must face up");
                Assert.IsFalse(FacesUp(back));
            });
        }

        [Test]
        public void CardView_FaceDown_NeverCarriesFaceArtwork_EvenAfterShowingACard()
        {
            WithCardView((view, front, back) =>
            {
                // A reused view: it showed a real card first, then becomes a hidden Charge.
                Call(view, "Bind", new PlayingCard(3, 0, CardSuit.Spades, CardRank.King), 0);
                Call(view, "ShowFaceDown", 0);

                Assert.IsFalse(front.enabled, "a face-down card's front is not drawn");
                Assert.IsNull(FrontTexture(front), "a face-down card holds no face texture");
                Assert.IsTrue(FacesUp(back), "the card back faces up");
                Assert.AreEqual(Back(Library()), back.sharedMaterial.GetTexture(BaseMap));

                PropertyInfo bound = view.GetType().GetProperty("Card");
                Assert.IsFalse(((PlayingCard)bound.GetValue(view)).IsValid, "no card identity behind a face-down view");
            });
        }

        [Test]
        public void CardView_VirtualMarker_UsesNoCardArtwork()
        {
            ScriptableObject library = Library();
            WithCardView((view, front, back) =>
            {
                Call(view, "ShowVirtualMarker", 4, 0);

                Texture shown = FrontTexture(front);
                Assert.AreNotEqual(Back(library), shown);
                foreach (PlayingCard card in AllCards()) Assert.AreNotEqual(Front(library, card), shown);
            });
        }

        [Test]
        public void CardView_PrintedSidesAreRenderOnly()
        {
            WithCardView((view, front, back) =>
            {
                Transform visual = view.transform.Find("Visual");
                Assert.AreEqual(0, visual.GetComponentsInChildren<Collider>(true).Length, "the artwork adds no colliders");
                Assert.IsNotNull(view.GetComponent<BoxCollider>(), "the card keeps its own collider");
            });
        }

        // ------------------------------------------------------------------ piles

        static Transform Prop(Scene scene, string viewType, string field)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    Component view = t.GetComponent(viewType);
                    if (view == null) continue;
                    return new SerializedObject(view).FindProperty(field).objectReferenceValue as Transform;
                }
            }
            return null;
        }

        static void AssertShowsOnlyTheBack(Transform pile, ScriptableObject library)
        {
            Assert.IsNotNull(pile);
            Texture2D back = Back(library);
            var fronts = new HashSet<Texture>();
            foreach (PlayingCard card in AllCards()) fronts.Add(Front(library, card));

            bool backOnTop = false;
            foreach (Renderer r in pile.GetComponentsInChildren<Renderer>(true))
            {
                foreach (Material m in r.sharedMaterials)
                {
                    Texture tex = m != null && m.HasProperty(BaseMap) ? m.GetTexture(BaseMap) : null;
                    Assert.IsFalse(fronts.Contains(tex), pile.name + " must never show a card face");
                    if (tex == back && FacesUp(r)) backOnTop = true;
                }
            }

            Assert.IsTrue(backOnTop, pile.name + " shows the card back on top");
        }

        [Test]
        public void DrawAndDiscardPiles_ShowTheCardBack_DiscardTintedRed()
        {
            ScriptableObject library = Library();
            Scene scene = EditorSceneManager.OpenPreviewScene(GameScene);
            try
            {
                Transform draw = Prop(scene, "DeckView", "deckProp");
                Transform discard = Prop(scene, "DiscardPileView", "pileProp");

                AssertShowsOnlyTheBack(draw, library);
                AssertShowsOnlyTheBack(discard, library);

                Color drawTint = new SerializedObject(draw.GetComponent("CardPileVisual")).FindProperty("tint").colorValue;
                Color discardTint = new SerializedObject(discard.GetComponent("CardPileVisual")).FindProperty("tint").colorValue;

                Assert.AreEqual(Color.white, drawTint, "the draw pile shows the back untouched");
                Assert.Greater(discardTint.r, discardTint.g + 0.3f, "the discard pile is marked red");
                Assert.Greater(discardTint.r, discardTint.b + 0.3f, "the discard pile is marked red");
                Assert.Greater(discardTint.g, 0.2f, "a tint, not a flat red: the artwork must stay readable");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
