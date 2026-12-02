using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Shields.Cards;
using Shields.Presentation;

namespace Shields.EditorTools
{
    /// <summary>
    /// Integrates the final SHIELDS card deck from <c>Assets/cards_png/</c>: texture import
    /// settings, the <see cref="CardVisualLibrary"/>, the shared card meshes and materials,
    /// the CardView prefab's front/back structure and the physical card piles in the
    /// scenes. Idempotent: running it again rebuilds the same assets in place (same GUIDs).
    ///
    /// The supplied files are named Suit_Number_Rank.png (C/D/H/S, 01-13, A 2-10 J Q K)
    /// plus BACK.png. A missing file stops the build and is reported; nothing is guessed.
    /// </summary>
    public static class CardDeckArtBuilder
    {
        public const string SourceFolder = "Assets/cards_png";
        public const string OutputFolder = "Assets/Art/Cards";
        public const string LibraryPath = OutputFolder + "/CardVisualLibrary.asset";
        public const string BackFile = SourceFolder + "/BACK.png";

        const string CardViewPrefab = "Assets/Prefabs/CardView.prefab";
        const string GameScene = "Assets/Scenes/GameScene.unity";
        const string MainMenuScene = "Assets/Scenes/MainMenuScene.unity";

        // Physical card: 63 x 88 mm, corners rounded like the artwork (34 px of 630 = 3.4 mm).
        public const float CardWidth = 0.063f;
        public const float CardLength = 0.088f;
        public const float CornerRadius = 0.0034f;
        const int CornerSegments = 8;

        // Card thickness and placement inside CardView (unchanged from the placeholder card).
        const float CardThickness = 0.0016f;
        const float CardCentreHeight = 0.001f;

        static readonly string[] SuitLetters = { "C", "D", "H", "S" };   // CardSuit order
        static readonly string[] RankNames = { "A", "2", "3", "4", "5", "6", "7", "8", "9", "10", "J", "Q", "K" };

        /// <summary>
        /// A faint floor of the card's own artwork on the front (emission, map set per card
        /// by CardView). The tavern has almost no ambient light, so a face turned away from
        /// every lamp (the upright public reveal) went black; lit cards look unchanged.
        /// </summary>
        public const float FrontAmbientLift = 0.18f;

        /// <summary>Discard pile: the same back, marked red. Multiplies the artwork.</summary>
        public static readonly Color DiscardTint = new Color(1f, 0.40f, 0.38f, 1f);

        /// <summary>The supplied file for a rank and suit, from the real naming scheme.</summary>
        public static string FrontFile(CardSuit suit, CardRank rank)
        {
            int r = (int)rank;
            return string.Format("{0}/{1}_{2:00}_{3}.png", SourceFolder, SuitLetters[(int)suit], r, RankNames[r - 1]);
        }

        [MenuItem("SHIELDS/Cards/Integrate Final Card Deck")]
        static void RunFromMenu()
        {
            Debug.Log(Run());
        }

        public static string Run()
        {
            var report = new StringBuilder();
            if (!AssetDatabase.IsValidFolder(OutputFolder)) AssetDatabase.CreateFolder("Assets/Art", "Cards");

            // 1. Artwork import settings and the catalog.
            CardVisualLibrary library = BuildLibrary(report);
            if (library == null) return report.ToString();

            // 2. Shared meshes, edge texture and materials.
            Mesh face = SaveMesh(BuildFaceMesh(), OutputFolder + "/Card_Face.asset");
            Mesh edge = SaveMesh(BuildEdgeMesh(), OutputFolder + "/Card_Edge.asset");
            Texture2D stripes = BuildStackEdgeTexture();

            Material front = LitMaterial(OutputFolder + "/Card_Front.mat", Color.white, null, true, FrontAmbientLift);
            Material back = LitMaterial(OutputFolder + "/Card_Back.mat", Color.white, library.Back, true, 0f);
            Material edgeMat = LitMaterial(OutputFolder + "/Card_Edge.mat", new Color(0.93f, 0.85f, 0.72f), null, false, 0f);
            Material stackEdge = LitMaterial(OutputFolder + "/Card_StackEdge.mat", Color.white, stripes, false, 0f);
            AssetDatabase.SaveAssets();

            // 3. The CardView prefab.
            BuildCardView(library, face, edge, front, back, edgeMat);
            report.AppendLine("CardView prefab rebuilt with Visual/FrontVisual/BackVisual/Edge.");

            // 4. Piles and loose cards in the scenes.
            report.AppendLine(ConvertScene(GameScene, face, edge, back, stackEdge, edgeMat));
            report.AppendLine(ConvertScene(MainMenuScene, face, edge, back, stackEdge, edgeMat));

            AssetDatabase.SaveAssets();
            return report.ToString();
        }

        // ------------------------------------------------------------------ artwork

        static CardVisualLibrary BuildLibrary(StringBuilder report)
        {
            var missing = new List<string>();
            var fronts = new Texture2D[CardVisualLibrary.FrontCount];

            foreach (CardSuit suit in System.Enum.GetValues(typeof(CardSuit)))
            {
                foreach (CardRank rank in System.Enum.GetValues(typeof(CardRank)))
                {
                    string path = FrontFile(suit, rank);
                    ConfigureCardTexture(path);
                    Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                    if (tex == null) missing.Add(path);
                    fronts[CardVisualLibrary.IndexOf(suit, rank)] = tex;
                }
            }

            ConfigureCardTexture(BackFile);
            Texture2D back = AssetDatabase.LoadAssetAtPath<Texture2D>(BackFile);
            if (back == null) missing.Add(BackFile);

            if (missing.Count > 0)
            {
                report.AppendLine("MISSING card artwork, nothing was changed: " + string.Join(", ", missing));
                return null;
            }

            CardVisualLibrary library = AssetDatabase.LoadAssetAtPath<CardVisualLibrary>(LibraryPath);
            if (library == null)
            {
                library = ScriptableObject.CreateInstance<CardVisualLibrary>();
                AssetDatabase.CreateAsset(library, LibraryPath);
            }

            library.EditorAssign(fronts, back);
            EditorUtility.SetDirty(library);
            report.AppendLine("CardVisualLibrary: 52 fronts + back mapped.");
            return library;
        }

        /// <summary>
        /// Playing-card import: high quality BC7, trilinear + anisotropic filtering for
        /// cards seen at a slant across the table, clamped edges and alpha for the rounded
        /// corners.
        ///
        /// The source is 630x880. Block compression needs sides that are multiples of 4,
        /// which 630 is not, so at native size Unity keeps it uncompressed RGBA32 (about
        /// 3 MB of GPU memory per card, ~156 MB for the deck). Resampled to the nearest
        /// power of two (512x1024) it compresses to BC7 (~0.7 MB per card, ~37 MB). The
        /// quad maps UV 0-1 to the 63:88 card, so the art keeps its exact proportions; a
        /// card on the table covers far fewer than 512 pixels, so nothing visible is lost.
        /// </summary>
        static void ConfigureCardTexture(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;

            importer.textureType = TextureImporterType.Default;
            importer.textureShape = TextureImporterShape.Texture2D;
            importer.sRGBTexture = true;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.npotScale = TextureImporterNPOTScale.ToNearest;
            importer.mipmapEnabled = true;
            importer.mipmapFilter = TextureImporterMipFilter.KaiserFilter;
            importer.mipMapBias = -0.3f;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 8;
            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.crunchedCompression = false;
            importer.SaveAndReimport();
        }

        // ------------------------------------------------------------------ meshes

        /// <summary>A unit quad in XZ facing +Y, UV (0,0) at -X/-Z. Scaled to the card footprint.</summary>
        static Mesh BuildFaceMesh()
        {
            var mesh = new Mesh { name = "Card_Face" };
            var v = new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(0.5f, 0f, -0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(-0.5f, 0f, 0.5f) };
            mesh.vertices = v;
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            var tris = new List<int>();
            AddTriangle(tris, v, 0, 2, 1, Vector3.up);
            AddTriangle(tris, v, 0, 3, 2, Vector3.up);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// The card's side wall: a rounded rectangle ring, open top and bottom, in a unit
        /// footprint (X and Z from -0.5 to 0.5) and unit height (Y from -0.5 to 0.5). The
        /// corners are elliptical in these units so that, scaled to 63 x 88 mm like the old
        /// cube, they become true 3.4 mm circles matching the artwork. Same bounds as the
        /// built-in cube, so everything sized from the old mesh keeps working.
        /// </summary>
        static Mesh BuildEdgeMesh()
        {
            float rx = CornerRadius / CardWidth;
            float rz = CornerRadius / CardLength;

            var ring = new List<Vector3>();
            var normals = new List<Vector3>();
            float[] cx = { 0.5f - rx, -(0.5f - rx), -(0.5f - rx), 0.5f - rx };
            float[] cz = { 0.5f - rz, 0.5f - rz, -(0.5f - rz), -(0.5f - rz) };

            for (int c = 0; c < 4; c++)
            {
                for (int s = 0; s <= CornerSegments; s++)
                {
                    float a = (c * 90f + 90f * s / CornerSegments) * Mathf.Deg2Rad;
                    float cos = Mathf.Cos(a), sin = Mathf.Sin(a);
                    ring.Add(new Vector3(cx[c] + cos * rx, 0f, cz[c] + sin * rz));

                    // A world-space circle normal, carried back through the non-uniform scale.
                    normals.Add(new Vector3(cos * CardWidth, 0f, sin * CardLength).normalized);
                }
            }
            ring.Add(ring[0]);
            normals.Add(normals[0]);

            // UV u runs along the real perimeter, v up the height.
            var lengths = new float[ring.Count];
            for (int i = 1; i < ring.Count; i++)
            {
                Vector3 d = ring[i] - ring[i - 1];
                lengths[i] = lengths[i - 1] + new Vector2(d.x * CardWidth, d.z * CardLength).magnitude;
            }
            float total = lengths[ring.Count - 1];

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            for (int i = 0; i < ring.Count; i++)
            {
                verts.Add(ring[i] + Vector3.down * 0.5f);
                verts.Add(ring[i] + Vector3.up * 0.5f);
                norms.Add(normals[i]);
                norms.Add(normals[i]);
                uvs.Add(new Vector2(lengths[i] / total, 0f));
                uvs.Add(new Vector2(lengths[i] / total, 1f));
            }

            var tris = new List<int>();
            Vector3[] v = verts.ToArray();
            for (int i = 0; i < ring.Count - 1; i++)
            {
                int b0 = i * 2, t0 = b0 + 1, b1 = b0 + 2, t1 = b0 + 3;
                Vector3 outward = (normals[i] + normals[i + 1]).normalized;
                AddTriangle(tris, v, b0, t0, t1, outward);
                AddTriangle(tris, v, b0, t1, b1, outward);
            }

            var mesh = new Mesh { name = "Card_Edge" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Adds a triangle wound so its front face points along <paramref name="facing"/>.</summary>
        static void AddTriangle(List<int> tris, Vector3[] v, int a, int b, int c, Vector3 facing)
        {
            Vector3 normal = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
            if (Vector3.Dot(normal, facing) >= 0f) { tris.Add(a); tris.Add(b); tris.Add(c); }
            else { tris.Add(a); tris.Add(c); tris.Add(b); }
        }

        static Mesh SaveMesh(Mesh mesh, string path)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }

            EditorUtility.CopySerialized(mesh, existing);
            existing.name = Path.GetFileNameWithoutExtension(path);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        /// <summary>
        /// One card's edge seen from the side: paper with a thin darker seam. Tiled up a
        /// pile's height (see <see cref="CardPileVisual"/>) it reads as stacked cards.
        /// </summary>
        static Texture2D BuildStackEdgeTexture()
        {
            string path = OutputFolder + "/CardStackEdge.png";
            var paper = new Color32(238, 222, 194, 255);
            var seam = new Color32(150, 118, 88, 255);

            var tex = new Texture2D(4, 8, TextureFormat.RGBA32, false);
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 4; x++)
                    tex.SetPixel(x, y, y == 0 ? seam : paper);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Default;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = true;
            importer.wrapModeU = TextureWrapMode.Clamp;
            importer.wrapModeV = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ------------------------------------------------------------------ materials

        /// <summary>
        /// URP Lit tuned for printed card stock in the tavern light: no metal, low
        /// smoothness (a faint satin sheen, no plastic shine), at most a faint ambient floor
        /// of the art itself. Cut-out alpha gives the artwork's rounded corners.
        /// </summary>
        static Material LitMaterial(string path, Color color, Texture texture, bool cutout, float ambientLift)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(lit);
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.shader = lit;
            mat.SetFloat("_WorkflowMode", 1f);
            mat.SetFloat("_Surface", 0f);
            mat.SetFloat("_Cull", (float)CullMode.Back);
            mat.SetColor("_BaseColor", color);
            mat.SetTexture("_BaseMap", texture);
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", 0.18f);
            mat.SetFloat("_SpecularHighlights", 1f);
            mat.SetFloat("_EnvironmentReflections", 1f);
            mat.SetTexture("_EmissionMap", null);
            mat.SetColor("_EmissionColor", Color.white * ambientLift);
            if (ambientLift > 0f)
            {
                // URP keeps _EMISSION only with an emissive GI flag. Cards are dynamic, so
                // "baked" never feeds a bake; it just keeps the keyword on.
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }

            mat.SetFloat("_AlphaClip", cutout ? 1f : 0f);
            mat.SetFloat("_Cutoff", 0.5f);
            if (cutout)
            {
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.SetOverrideTag("RenderType", "TransparentCutout");
                mat.renderQueue = (int)RenderQueue.AlphaTest;
            }
            else
            {
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.SetOverrideTag("RenderType", "Opaque");
                mat.renderQueue = -1;
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ------------------------------------------------------------------ CardView prefab

        static void BuildCardView(CardVisualLibrary library, Mesh face, Mesh edge, Material front, Material back, Material edgeMat)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(CardViewPrefab);
            try
            {
                // The placeholder cube face is replaced by the printed sides below.
                Transform oldFace = root.transform.Find("Face");
                if (oldFace != null) Object.DestroyImmediate(oldFace.gameObject);

                Transform visual = Child(root.transform, "Visual");
                visual.SetSiblingIndex(0);
                visual.localPosition = new Vector3(0f, CardCentreHeight, 0f);
                visual.localRotation = Quaternion.identity;
                visual.localScale = Vector3.one;

                Vector3 footprint = new Vector3(CardWidth, 1f, CardLength);
                float half = CardThickness * 0.5f;

                MeshRenderer frontR = Part(visual, "FrontVisual", face, front,
                    new Vector3(0f, half, 0f), Quaternion.identity, footprint);

                // Turned over the long axis: when the whole card is turned face down it lies
                // exactly like a front, upright and unmirrored.
                MeshRenderer backR = Part(visual, "BackVisual", face, back,
                    new Vector3(0f, -half, 0f), Quaternion.Euler(0f, 0f, 180f), footprint);

                Part(visual, "Edge", edge, edgeMat, Vector3.zero, Quaternion.identity,
                    new Vector3(CardWidth, CardThickness, CardLength));

                CardView view = root.GetComponent<CardView>();
                view.BindArtwork(library, visual, frontR, backR);

                PrefabUtility.SaveAsPrefabAsset(root, CardViewPrefab);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static Transform Child(Transform parent, string name)
        {
            Transform child = parent.Find(name);
            if (child != null) return child;

            child = new GameObject(name).transform;
            child.SetParent(parent, false);
            return child;
        }

        /// <summary>A render-only part: mesh and material, never a collider.</summary>
        static MeshRenderer Part(Transform parent, string name, Mesh mesh, Material material,
            Vector3 position, Quaternion rotation, Vector3 scale)
        {
            Transform t = Child(parent, name);
            t.localPosition = position;
            t.localRotation = rotation;
            t.localScale = scale;

            foreach (Collider c in t.GetComponents<Collider>()) Object.DestroyImmediate(c);

            MeshFilter filter = t.GetComponent<MeshFilter>();
            if (filter == null) filter = t.gameObject.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            MeshRenderer renderer = t.GetComponent<MeshRenderer>();
            if (renderer == null) renderer = t.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            return renderer;
        }

        // ------------------------------------------------------------------ scenes

        /// <summary>
        /// Swaps a scene's placeholder card cubes for the card meshes, keeping each
        /// object's transform, collider and references exactly as they were. Piles get
        /// striped edges and the card back on top; the discard pile is tinted red.
        /// </summary>
        static string ConvertScene(string scenePath, Mesh face, Mesh edge, Material back, Material stackEdge, Material edgeMat)
        {
            Scene scene = SceneManager.GetSceneByPath(scenePath);
            bool opened = false;
            if (!scene.isLoaded)
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                opened = true;
            }

            var done = new List<string>();
            foreach (GameObject top in scene.GetRootGameObjects())
            {
                foreach (DeckView deck in top.GetComponentsInChildren<DeckView>(true))
                {
                    Transform prop = new SerializedObject(deck).FindProperty("deckProp").objectReferenceValue as Transform;
                    if (prop != null && ConvertPile(prop.gameObject, face, edge, back, stackEdge, Color.white)) done.Add(prop.name);
                }

                foreach (DiscardPileView discard in top.GetComponentsInChildren<DiscardPileView>(true))
                {
                    Transform prop = new SerializedObject(discard).FindProperty("pileProp").objectReferenceValue as Transform;
                    if (prop != null && ConvertPile(prop.gameObject, face, edge, back, stackEdge, DiscardTint)) done.Add(prop.name);
                }

                // Main menu dressing: a deck and loose face-down cards on the table.
                foreach (MeshRenderer r in top.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!IsPlaceholderCard(r)) continue;

                    bool loose = r.transform.localScale.y < 0.005f;
                    if (loose ? ConvertLooseCard(r.gameObject, face, edge, back, edgeMat)
                              : ConvertPile(r.gameObject, face, edge, back, stackEdge, Color.white))
                        done.Add(r.name);
                }
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            if (opened) EditorSceneManager.CloseScene(scene, true);

            return scenePath + ": " + (done.Count > 0 ? string.Join(", ", done) : "nothing to convert");
        }

        /// <summary>A built-in cube wearing one of the old placeholder card materials.</summary>
        static bool IsPlaceholderCard(MeshRenderer r)
        {
            // Only plain scene dressing; prefab instances belong to their own assets.
            if (PrefabUtility.IsPartOfPrefabInstance(r)) return false;

            MeshFilter f = r.GetComponent<MeshFilter>();
            if (f == null || f.sharedMesh == null || f.sharedMesh.name != "Cube") return false;

            Material m = r.sharedMaterial;
            return m != null && (m.name == "Proto_CardBack" || m.name == "Proto_DiscardBack" || m.name == "Proto_CardFace");
        }

        static bool ConvertPile(GameObject pile, Mesh face, Mesh edge, Material back, Material stackEdge, Color tint)
        {
            MeshRenderer edgeR = SetMesh(pile, edge, stackEdge);
            if (edgeR == null) return false;

            MeshRenderer topR = Part(pile.transform, "TopCard", face, back,
                new Vector3(0f, 0.5f, 0f), Quaternion.identity, Vector3.one);

            CardPileVisual visual = pile.GetComponent<CardPileVisual>();
            if (visual == null) visual = pile.AddComponent<CardPileVisual>();
            visual.BindParts(edgeR, topR, tint);
            EditorUtility.SetDirty(visual);
            return true;
        }

        static bool ConvertLooseCard(GameObject card, Mesh face, Mesh edge, Material back, Material edgeMat)
        {
            if (SetMesh(card, edge, edgeMat) == null) return false;

            Part(card.transform, "TopCard", face, back, new Vector3(0f, 0.5f, 0f), Quaternion.identity, Vector3.one);
            return true;
        }

        static MeshRenderer SetMesh(GameObject go, Mesh mesh, Material material)
        {
            MeshFilter filter = go.GetComponent<MeshFilter>();
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            if (filter == null || renderer == null) return null;

            filter.sharedMesh = mesh;
            renderer.sharedMaterial = material;
            EditorUtility.SetDirty(filter);
            EditorUtility.SetDirty(renderer);
            return renderer;
        }
    }
}
