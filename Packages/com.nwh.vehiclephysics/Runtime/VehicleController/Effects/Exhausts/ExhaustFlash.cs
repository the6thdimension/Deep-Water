// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using Random = UnityEngine.Random;

#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Controls exhaust flash effects that create brief, bright flame bursts from exhaust pipes
    /// during engine operation, gear shifts, and rev limiter engagement.
    /// </summary>
    /// <remarks>
    /// Writes material emission properties, so the flash materials need an emission-enabled shader.
    /// Flashes are event driven: the rev limiter and gear shift roll flashChance, while NOSModule and
    /// direct Flash() calls fire unconditionally and are bounded only by flashDuration. The rolled
    /// path is skipped while the engine is off, cranking, or below MinFlashRpmPercent, unless
    /// flashWhenEngineOff is set.
    /// </remarks>
    [Serializable]
    public partial class ExhaustFlash : Effect
    {
        private static readonly int         MainTex     = Shader.PropertyToID("_MainTex");
        private static readonly int         BaseMap     = Shader.PropertyToID("_BaseMap");
        private static readonly int         EmissionTex = Shader.PropertyToID("_EmissionMap");

        /// <summary>
        /// Probability that a flash fires on each rev-limiter or shift event (0-1 range).
        /// Higher values create more frequent flashing effects.
        /// </summary>
        /// <remarks>
        /// 0.05-0.1 is occasional and realistic for most engines, 0.15-0.3 suits a performance car,
        /// 0.4-0.8 suits a race car or a backfiring engine.
        /// </remarks>
        public float flashChance = 0.2f;

        /// <summary>
        /// Duration of each flash effect in seconds.
        /// Controls how long the flash remains visible before fading out.
        /// </summary>
        /// <remarks>
        /// 0.02-0.05 s resembles a real exhaust flame, 0.08-0.15 s is easier to see as gameplay
        /// feedback, 0.2 s and up is showy rather than realistic.
        /// </remarks>
        public float flashDuration = 0.05f;

        /// <summary>
        /// Optional Unity Light components that will flash in sync with the exhaust flash effect.
        /// Used to illuminate surroundings during flash events.
        /// </summary>
        /// <remarks>
        /// Keep range and intensity moderate; these switch on and off at the flash rate.
        /// </remarks>
        public List<Light> flashLights = new();

        /// <summary>
        /// Enable flashing when the engine hits the rev limiter.
        /// Makes over-revving visible through exhaust flashes.
        /// </summary>
        public bool flashOnRevLimiter = true;

        /// <summary>
        /// Enable flashing during gear shifts, particularly with aggressive shift patterns.
        /// Adds visual feedback for transmission events.
        /// </summary>
        public bool flashOnShift = true;

        /// <summary>
        /// Allow flashes while the engine is off/idling. Off by default so a dead engine shuffling
        /// D/N/R (automatic N to R and back) does not spam flashes. Matches the exhaust pop guard.
        /// </summary>
        public bool flashWhenEngineOff = false;

        /// <summary>
        /// Textures representing exhaust flash. If multiple textures are assigned, a random texture will be chosen for each
        /// flash.
        /// </summary>
        [Tooltip(
            "Textures representing exhaust flash. If multiple are assigned a random texture will be chosen for each flash.")]
        public List<Texture2D> flashTextures = new();

        /// <summary>
        /// Mesh renderer(s) for the exhaust flash meshes.
        /// </summary>
        [Tooltip("Mesh renderer(s) for the exhaust flash meshes.")]
        public List<MeshRenderer> meshRenderers = new();

        /// <summary>
        /// Unity event triggered each time an exhaust flash occurs.
        /// Use this to synchronize additional effects like camera shake, sound, or particle systems.
        /// </summary>
        /// <remarks>
        /// Fires as the flash begins, before the visual runs out its flashDuration.
        /// </remarks>
        public UnityEvent onFlash = new();

        private bool _isFlashing;
        private Coroutine _flashCoroutine;
        private MaterialPropertyBlock _mpb;


        public override void VC_SetDefaults()
        {
            base.VC_SetDefaults();

            flashLights   = new List<Light>();
            flashTextures = new List<Texture2D>();
            meshRenderers = new List<MeshRenderer>();
        }


        public override bool VC_Enable(bool calledByParent)
        {
            if (base.VC_Enable(calledByParent))
            {
                // clear first so a flag toggled while enabled cannot leave a stale or duplicate listener
                vehicleController.powertrain.engine.onRevLimiter.RemoveListener(FlashWithChance);
                vehicleController.powertrain.transmission.onShift.RemoveListener(FlashWithChance);

                if (flashOnRevLimiter)
                {
                    vehicleController.powertrain.engine.onRevLimiter.AddListener(FlashWithChance);
                }

                if (flashOnShift)
                {
                    vehicleController.powertrain.transmission.onShift.AddListener(FlashWithChance);
                }

                return true;
            }

            return false;
        }


        public override bool VC_Disable(bool calledByParent)
        {
            if (base.VC_Disable(calledByParent))
            {
                vehicleController.powertrain.engine.onRevLimiter.RemoveListener(FlashWithChance);
                vehicleController.powertrain.transmission.onShift.RemoveListener(FlashWithChance);

                CancelFlash();

                return true;
            }

            return false;
        }


        /// <summary>
        /// Stops any flash in progress and puts the flash meshes and lights back into the off state.
        /// </summary>
        private void CancelFlash()
        {
            if (_flashCoroutine != null)
            {
                vehicleController.StopCoroutine(_flashCoroutine);
                _flashCoroutine = null;
            }

            foreach (MeshRenderer renderer in meshRenderers)
            {
                if (renderer == null) continue;
                renderer.enabled = false;
            }

            foreach (Light light in flashLights)
            {
                if (light == null) continue;
                light.enabled = false;
            }

            _isFlashing = false;
        }


        /// <summary>
        /// Triggers a single flash immediately and invokes the onFlash event.
        /// </summary>
        /// <remarks>
        /// Persistent UnityEvent listeners bind by name and argument count, so this no-argument form
        /// is what pre-14.0 scene and prefab wiring resolves to.
        /// </remarks>
        public void Flash()
        {
            Flash(true);
        }


        /// <summary>
        /// Triggers a single flash immediately.
        /// </summary>
        /// <param name="triggerEvent">Whether to invoke the onFlash event.</param>
        public void Flash(bool triggerEvent)
        {
            if (_isFlashing)
            {
                return;
            }

            _flashCoroutine = vehicleController.StartCoroutine(FlashCoroutine(triggerEvent));
        }


        // rpm fraction below which a flash is not a combustion event (idle, or D/N/R selection at rest)
        private const float MinFlashRpmPercent = 0.4f;

        /// <summary>
        /// Rolls flashChance and flashes if it passes, invoking the onFlash event. Event-driven entry
        /// (rev limiter / shift); skips when the engine isn't actually firing unless flashWhenEngineOff.
        /// </summary>
        public void FlashWithChance()
        {
            if (!flashWhenEngineOff)
            {
                var engine = vehicleController.powertrain.engine;
                if (!engine.isRunning || engine.starterActive || engine.rpmPercent < MinFlashRpmPercent)
                {
                    return;
                }
            }

            FlashWithChance(true, flashChance);
        }


        /// <summary>
        /// Rolls the given chance and flashes if it passes.
        /// </summary>
        /// <param name="triggerEvent">Whether to invoke the onFlash event.</param>
        /// <param name="chance">Flash probability in the 0-1 range.</param>
        public void FlashWithChance(bool triggerEvent, float chance)
        {
            if (Random.Range(0f, 1f) < chance && !_isFlashing)
            {
                _flashCoroutine = vehicleController.StartCoroutine(FlashCoroutine(triggerEvent));
            }
        }


        private IEnumerator FlashCoroutine(bool triggerEvent)
        {
            if (_isFlashing)
            {
                yield break;
            }

            _isFlashing = true;

            int textureCount = flashTextures.Count;
            if (textureCount == 0)
            {
                _isFlashing = false;
                yield break;
            }

            _mpb ??= new MaterialPropertyBlock();
            foreach (MeshRenderer renderer in meshRenderers)
            {
                if (renderer == null) continue;
                int randomTex = Random.Range(0, textureCount);
                renderer.GetPropertyBlock(_mpb);
                _mpb.SetTexture(MainTex,     flashTextures[randomTex]);
                _mpb.SetTexture(BaseMap,     flashTextures[randomTex]);
                _mpb.SetTexture(EmissionTex, flashTextures[randomTex]);
                renderer.SetPropertyBlock(_mpb);
                float r = Random.Range(0.2f, 0.6f);
                renderer.transform.localScale = new Vector3(r, r, r);
                renderer.enabled              = true;
            }

            foreach (Light light in flashLights)
            {
                if (light == null) continue;
                light.enabled = true;
            }

            if (triggerEvent)
            {
                onFlash.Invoke();
            }

            yield return new WaitForSeconds(Random.Range(flashDuration * 0.5f, flashDuration * 1.5f));

            foreach (MeshRenderer renderer in meshRenderers)
            {
                if (renderer == null) continue;
                renderer.enabled = false;
            }

            foreach (Light light in flashLights)
            {
                if (light == null) continue;
                light.enabled = false;
            }

            _isFlashing     = false;
            _flashCoroutine = null;

            yield return null;
        }
    }
}

#if UNITY_EDITOR

namespace NWH.VehiclePhysics2.Effects
{
    [CustomPropertyDrawer(typeof(ExhaustFlash))]
    public partial class ExhaustFlashDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.Field("flashOnRevLimiter");
            drawer.Field("flashOnShift");
            drawer.Field("flashWhenEngineOff");
            drawer.Field("flashChance");
            drawer.Field("flashDuration", true, "s");
            drawer.ReorderableList("meshRenderers");
            drawer.ReorderableList("flashTextures");
            drawer.ReorderableList("flashLights");

            drawer.BeginSubsection("Events");
            drawer.Field("onFlash");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif