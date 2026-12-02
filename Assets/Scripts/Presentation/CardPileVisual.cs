using UnityEngine;

namespace Shields.Presentation
{
    /// <summary>
    /// Look of a stack of face-down cards (the draw pile, the discard pile): the shared card
    /// back on top and striped card edges down the sides, one stripe per card thickness.
    /// An optional tint marks a pile apart without touching the artwork underneath.
    ///
    /// Purely cosmetic and per-renderer (MaterialPropertyBlock), so the shared card
    /// materials and textures are never duplicated. It knows no card identities.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class CardPileVisual : MonoBehaviour
    {
        [Tooltip("Multiplies the card back and the edges. White leaves the artwork untouched.")]
        [SerializeField] Color tint = Color.white;

        [Tooltip("Thickness of one card in the stack, for the edge stripes (meters).")]
        [SerializeField] float cardThickness = 0.0006f;

        [Tooltip("The side walls of the stack.")]
        [SerializeField] Renderer edgeRenderer;

        [Tooltip("The card back lying on top of the stack.")]
        [SerializeField] Renderer topRenderer;

        static MaterialPropertyBlock _block;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");

        public Color Tint { get { return tint; } }
        public Renderer TopRenderer { get { return topRenderer; } }

        void OnEnable()
        {
            Apply();
        }

        void OnValidate()
        {
            Apply();
        }

        /// <summary>Pushes the tint and stripe density to the renderers.</summary>
        public void Apply()
        {
            if (_block == null) _block = new MaterialPropertyBlock();

            if (edgeRenderer != null)
            {
                float height = Mathf.Abs(edgeRenderer.transform.lossyScale.y);
                float stripes = Mathf.Max(1f, height / Mathf.Max(0.0001f, cardThickness));

                _block.Clear();
                _block.SetColor(BaseColorId, tint);
                _block.SetVector(BaseMapStId, new Vector4(1f, stripes, 0f, 0f));
                edgeRenderer.SetPropertyBlock(_block);
            }

            if (topRenderer != null)
            {
                if (tint == Color.white)
                {
                    topRenderer.SetPropertyBlock(null);
                }
                else
                {
                    _block.Clear();
                    _block.SetColor(BaseColorId, tint);
                    topRenderer.SetPropertyBlock(_block);
                }
            }
        }

        /// <summary>Wires the parts from code, so the scene objects can be built headlessly.</summary>
        public void BindParts(Renderer edge, Renderer top, Color pileTint)
        {
            edgeRenderer = edge;
            topRenderer = top;
            tint = pileTint;
            Apply();
        }
    }
}
