using UnityEngine;

namespace Shields.Presentation
{
    /// <summary>
    /// The Charge fire burning on a hand: a second renderer that draws the hand's own
    /// skinned mesh, on the same bones, with the "Shields/Charge Hand Flame Shell" shader.
    /// The fire therefore covers exactly the hand and follows every finger; it never
    /// reaches the table.
    ///
    /// Presentation only. It never changes the hand's renderer, materials, mesh, bones or
    /// weights: it only reads them. Destroying this object removes the fire completely.
    /// </summary>
    [DisallowMultipleComponent]
    public class ChargeHandFlame : MonoBehaviour
    {
        /// <summary>Resources path of the shell material (Shields/Charge Hand Flame Shell).</summary>
        public const string MaterialPath = "ChargeHandFlameShell";

        const float FadeInSeconds = 0.35f;

        static readonly int IgniteId = Shader.PropertyToID("_Ignite");
        static readonly int SeedId = Shader.PropertyToID("_Seed");

        static Material _material;

        SkinnedMeshRenderer _shell;
        MaterialPropertyBlock _block;
        float _seed;
        float _litAt;

        /// <summary>
        /// Sets a hand on fire. Returns the fire's object (a child of the hand's skin), or
        /// null when there is no skinned hand or no shell material.
        /// </summary>
        public static GameObject Ignite(SkinnedMeshRenderer hand)
        {
            if (hand == null || hand.sharedMesh == null) return null;

            if (_material == null) _material = Resources.Load<Material>(MaterialPath);
            if (_material == null) return null;

            GameObject go = new GameObject("ChargeHandFlameVFX");
            go.layer = hand.gameObject.layer;
            go.transform.SetParent(hand.transform, false);

            SkinnedMeshRenderer shell = go.AddComponent<SkinnedMeshRenderer>();
            shell.sharedMesh = hand.sharedMesh;
            shell.bones = hand.bones;
            shell.rootBone = hand.rootBone;
            shell.localBounds = hand.localBounds;
            shell.updateWhenOffscreen = hand.updateWhenOffscreen;
            shell.quality = hand.quality;

            Material[] materials = new Material[Mathf.Max(1, hand.sharedMesh.subMeshCount)];
            for (int i = 0; i < materials.Length; i++) materials[i] = _material;
            shell.sharedMaterials = materials;

            shell.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            shell.receiveShadows = false;
            shell.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            shell.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            ChargeHandFlame flame = go.AddComponent<ChargeHandFlame>();
            flame._shell = shell;
            flame._seed = Random.value * 100f;
            flame._litAt = Time.time;
            flame.Apply(0f);
            return go;
        }

        void Update()
        {
            float lit = FadeInSeconds > 0f ? Mathf.Clamp01((Time.time - _litAt) / FadeInSeconds) : 1f;
            Apply(Mathf.SmoothStep(0f, 1f, lit));
            if (lit >= 1f) enabled = false;
        }

        void Apply(float ignite)
        {
            if (_shell == null) return;
            if (_block == null) _block = new MaterialPropertyBlock();

            _block.Clear();
            _block.SetFloat(IgniteId, ignite);
            _block.SetFloat(SeedId, _seed);
            _shell.SetPropertyBlock(_block);
        }
    }
}
