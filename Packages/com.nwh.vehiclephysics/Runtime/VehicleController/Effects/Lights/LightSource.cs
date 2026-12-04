// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using UnityEngine;
using UnityEngine.Events;
#if UNITY_EDITOR
using UnityEditor;
using NWH.NUI;
#endif

#endregion

namespace NWH.VehiclePhysics2.Effects
{
    /// <summary>
    /// Vehicle light source, either a Unity Light component or an emissive mesh material.
    /// Used for headlights, brake lights, turn signals, and other vehicle illumination.
    /// </summary>
    /// <remarks>
    /// Light mode lights the scene through a Unity Light, which is what headlights need. Mesh mode
    /// only drives material emission, cheaper and enough for brake lights, indicators and markers.
    /// Mesh sources register their color on the renderer slot they share, so a lens driven by several
    /// groups (brake over tail) shows the brightest active request rather than whichever group wrote
    /// last. TurnOn/TurnOff are no-ops unless the logical <see cref="isOn"/> state actually changes;
    /// only <see cref="Reconcile"/> re-applies against the physical state.
    /// </remarks>
    [Serializable]
    public partial class LightSource
    {
        /// <summary>
        /// Defines the implementation type for the light source.
        /// </summary>
        public enum LightType
        {
            /// <summary>Uses Unity Light component for actual scene illumination</summary>
            Light,
            /// <summary>Uses emissive mesh material for visual-only indication</summary>
            Mesh,
        }

        private static readonly int    EmissionColor   = Shader.PropertyToID("_EmissionColor");
        private static readonly string EmissionKeyword = "_EMISSION";

        /// <summary>
        /// A runtime material instance owned by one renderer slot. Every LightSource that wants the slot
        /// lit registers its own color here; the slot resolves to the brightest registered color instead
        /// of whichever writer touched it last. Two groups sharing one lens (brake over tail) therefore
        /// neither fight nor leave residue when one of them lets go.
        /// </summary>
        private sealed class MaterialInstanceEntry
        {
            public MeshRenderer renderer;
            public int          materialIndex;
            public Material     originalMaterial;
            public Material     instanceMaterial;

            public readonly System.Collections.Generic.Dictionary<LightSource, Color> RequestedColors = new();
        }

        private static readonly System.Collections.Generic.Dictionary<MeshRenderer,
            System.Collections.Generic.Dictionary<int, MaterialInstanceEntry>> MaterialInstances = new();

        [NonSerialized] private bool                  _configurationErrorLogged;
        [NonSerialized] private MaterialInstanceEntry _materialInstance;


        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetMaterialInstances()
        {
            MaterialInstances.Clear();
        }

        /// <summary>
        /// HDR emission color of the emissive material. Mesh mode only - written to the material's
        /// emission color and the renderer's property block override. Light mode ignores this field;
        /// it uses the Light component's own color and only toggles Light.enabled.
        /// </summary>
        [ColorUsage(true, true)]
        [Tooltip("The color of the emitted light.")]
        public Color emissionColor;

        /// <summary>
        /// Unity Light component (point, spot or directional) used only when type is Light.
        /// </summary>
        [Tooltip(
            "Light (point/spot/directional/etc.) representing the vehicle light. Will only be used if light type is set to\r\nLight.")]
        public Light light;

        /// <summary>
        /// MeshRenderer whose material emission is toggled. Used only when type is Mesh, and the
        /// material must support emission (Standard shader or HDRP Lit).
        /// </summary>
        [Tooltip(
            "Mesh renderer using standard shader. Emission on the material will be turned on or off depending on light state.")]
        public MeshRenderer meshRenderer;

        /// <summary>
        /// Called when the light is turned off.
        /// </summary>
        [Tooltip("Called when the light is turned off.")]
        public UnityEvent onLightTurnedOff = new();

        /// <summary>
        /// Called when the light is turned on.
        /// </summary>
        [Tooltip("Called when the light is turned on.")]
        public UnityEvent onLightTurnedOn = new();

        /// <summary>
        /// Material array index to modify when the MeshRenderer has multiple materials.
        /// Use 0 for single-material meshes. Only relevant when type is set to Mesh.
        /// </summary>
        [Tooltip("If your mesh has more than one material, set this number to the index of the required material.")]
        public int rendererMaterialIndex;

        /// <summary>
        /// Type of the light.
        /// </summary>
        [Tooltip("Type of the light.")]
        public LightType type;

        /// <summary>
        /// Gets whether the light source is currently turned on.
        /// Updated by TurnOn() and TurnOff() methods.
        /// </summary>
        [NonSerialized] public bool isOn;

        /// <summary>Pre-14.0 name of <see cref="isOn" />.</summary>
        [Obsolete("Renamed to isOn.")]
        public bool IsOn => isOn;


        /// <summary>
        /// Turns off the light source by disabling the Light component or removing material emission.
        /// Invokes onLightTurnedOff event. Has no effect if already off.
        /// </summary>
        public virtual void TurnOff()
        {
            SetState(false, true, false);
        }


        /// <summary>
        /// Turns on the light source by enabling the Light component or applying material emission.
        /// Invokes onLightTurnedOn event. Has no effect if already on.
        /// </summary>
        public virtual void TurnOn()
        {
            SetState(true, true, false);
        }


        /// <summary>
        /// Applies a logical state to the backing Light or material without publishing a transition event.
        /// Used when a manager is enabled so authored component/material state cannot disagree with <see cref="isOn"/>.
        /// </summary>
        public void Reconcile(bool turnOn)
        {
            SetState(turnOn, false, true);
        }


        /// <summary>
        /// Restores the renderer's original shared material and destroys this source's runtime material reference.
        /// The shared instance is released only after every LightSource using the same renderer slot lets it go.
        /// </summary>
        public void ReleaseMaterialInstance()
        {
            if (_materialInstance == null)
            {
                return;
            }

            MaterialInstanceEntry entry = _materialInstance;
            _materialInstance = null;
            entry.RequestedColors.Remove(this);
            RecomputeSlot(entry);
            if (entry.RequestedColors.Count > 0)
            {
                return;
            }

            if (entry.renderer)
            {
                Material[] materials = entry.renderer.sharedMaterials;
                if (entry.materialIndex >= 0 && entry.materialIndex < materials.Length &&
                    materials[entry.materialIndex] == entry.instanceMaterial)
                {
                    materials[entry.materialIndex] = entry.originalMaterial;
                    entry.renderer.sharedMaterials = materials;
                }

                // The authored material may have emission enabled. Keep the disabled vehicle visually off after
                // restoring that shared asset; the next state application replaces this per-renderer override.
                SetRendererEmissionOverride(entry.renderer, entry.materialIndex, Color.black);
            }

            if (entry.instanceMaterial)
            {
                UnityEngine.Object.Destroy(entry.instanceMaterial);
            }

            if (entry.renderer && MaterialInstances.TryGetValue(entry.renderer, out var rendererEntries))
            {
                rendererEntries.Remove(entry.materialIndex);
                if (rendererEntries.Count == 0)
                {
                    MaterialInstances.Remove(entry.renderer);
                }
            }
        }


        private void SetState(bool turnOn, bool invokeEvent, bool force)
        {
            bool isTransition = isOn != turnOn;
            if (force)
            {
                // Reconcile/enable path: the only place a physical re-check happens. Skip the write when
                // the backing object AND this source's request on a shared slot already agree, so an
                // authored material or prefab-enabled Light that is consistent needs no touch at all.
                if (PhysicalStateMatches(turnOn) && RegistrationMatches(turnOn))
                {
                    isOn = turnOn;
                    return;
                }
            }
            else if (!isTransition)
            {
                // TurnOn/TurnOff are documented no-ops on the current logical state. They never probe
                // the backing object; a slot shared with another group is corrected by that group's own
                // transitions through the additive recompute, not by re-applying from here.
                return;
            }

            ApplyPhysicalState(turnOn);
            // Consume the logical transition even for invalid configuration. This prevents an empty list element or
            // bad material index from publishing/logging the same transition every frame.
            isOn = turnOn;

            // Events follow the logical transition, not whether a Light or renderer was found, so a
            // LightSource with no backing object still works as a pure event hook.
            if (invokeEvent && isTransition)
            {
                if (turnOn)
                {
                    onLightTurnedOn.Invoke();
                }
                else
                {
                    onLightTurnedOff.Invoke();
                }
            }
        }


        private bool ApplyPhysicalState(bool turnOn)
        {
            if (type == LightType.Light)
            {
                if (!light)
                {
                    return false;
                }

                light.enabled = turnOn;
                return true;
            }

            if (!Application.isPlaying)
            {
                return false;
            }

            if (!turnOn && _materialInstance == null && TryGetSharedMaterial(out Material sharedMaterial) &&
                MaterialStateMatches(sharedMaterial, false))
            {
                return true;
            }

            if (!TryGetMaterialInstance(out _))
            {
                return false;
            }

            #if NWH_HDRP
            Color appliedColor = turnOn ? emissionColor * 100000f : Color.black;
            #else
            Color appliedColor = turnOn ? emissionColor : Color.black;
            #endif

            if (turnOn)
            {
                _materialInstance.RequestedColors[this] = appliedColor;
            }
            else
            {
                _materialInstance.RequestedColors.Remove(this);
            }
            RecomputeSlot(_materialInstance);

            return true;
        }


        /// <summary>
        /// Rewrites the slot's emission from the registered request set: keyword on and the brightest
        /// registered color while any source holds a request, off when none do. Every writer goes through
        /// this, so the result depends on who wants the slot rather than on who wrote last.
        /// </summary>
        private static void RecomputeSlot(MaterialInstanceEntry entry)
        {
            Material material = entry.instanceMaterial;
            if (!material)
            {
                return;
            }

            bool  anyRequested    = false;
            Color brightest       = Color.black;
            float brightestLumina = 0f;
            foreach (Color color in entry.RequestedColors.Values)
            {
                float luminance = color.r * 0.2126f + color.g * 0.7152f + color.b * 0.0722f;
                if (!anyRequested || luminance > brightestLumina)
                {
                    anyRequested    = true;
                    brightest       = color;
                    brightestLumina = luminance;
                }
            }

            #if NWH_HDRP
            material.SetFloat("_UseEmissiveIntensity", anyRequested ? 1f : 0f);
            material.SetColor("_EmissiveColor", brightest);
            #else
            if (anyRequested)
            {
                material.EnableKeyword(EmissionKeyword);
            }
            else
            {
                material.DisableKeyword(EmissionKeyword);
            }
            material.SetColor(EmissionColor, brightest);
            #endif

            SetRendererEmissionOverride(entry.renderer, entry.materialIndex, brightest);
        }


        private bool PhysicalStateMatches(bool turnOn)
        {
            if (type == LightType.Light)
            {
                return !light || light.enabled == turnOn;
            }

            if (!Application.isPlaying || !meshRenderer)
            {
                return true;
            }

            if (_materialInstance != null && _materialInstance.instanceMaterial)
            {
                return MaterialStateMatches(_materialInstance.instanceMaterial, turnOn);
            }

            return TryGetSharedMaterial(out Material sharedMaterial) && MaterialStateMatches(sharedMaterial, turnOn);
        }


        private bool RegistrationMatches(bool turnOn)
        {
            if (type != LightType.Light && Application.isPlaying && meshRenderer)
            {
                return _materialInstance != null &&
                       _materialInstance.RequestedColors.ContainsKey(this) == turnOn;
            }

            return true;
        }


        private static bool MaterialStateMatches(Material material, bool turnOn)
        {
            if (!material)
            {
                return !turnOn;
            }

            #if NWH_HDRP
            bool enabled = material.HasProperty("_UseEmissiveIntensity") &&
                           material.GetFloat("_UseEmissiveIntensity") > 0.5f;
            #else
            bool enabled = material.IsKeywordEnabled(EmissionKeyword);
            #endif
            return enabled == turnOn;
        }


        private bool TryGetMaterialInstance(out Material material)
        {
            material = null;
            if (!meshRenderer)
            {
                return false;
            }

            if (_materialInstance != null)
            {
                if (_materialInstance.renderer == meshRenderer &&
                    _materialInstance.materialIndex == rendererMaterialIndex &&
                    _materialInstance.instanceMaterial)
                {
                    material = _materialInstance.instanceMaterial;
                    return true;
                }

                ReleaseMaterialInstance();
            }

            if (MaterialInstances.TryGetValue(meshRenderer, out var rendererEntries) &&
                rendererEntries.TryGetValue(rendererMaterialIndex, out MaterialInstanceEntry existingEntry) &&
                existingEntry.instanceMaterial)
            {
                _materialInstance         = existingEntry;
                _configurationErrorLogged = false;
                material                  = existingEntry.instanceMaterial;
                return true;
            }

            if (!TryGetSharedMaterial(out Material originalMaterial))
            {
                return false;
            }

            Material instanceMaterial = new Material(originalMaterial)
            {
                name = originalMaterial.name + " (Vehicle Light Instance)",
            };
            Material[] materials = meshRenderer.sharedMaterials;
            materials[rendererMaterialIndex] = instanceMaterial;
            meshRenderer.sharedMaterials     = materials;

            var entry = new MaterialInstanceEntry
            {
                renderer         = meshRenderer,
                materialIndex    = rendererMaterialIndex,
                originalMaterial = originalMaterial,
                instanceMaterial = instanceMaterial,
            };
            if (rendererEntries == null)
            {
                rendererEntries = new System.Collections.Generic.Dictionary<int, MaterialInstanceEntry>();
                MaterialInstances.Add(meshRenderer, rendererEntries);
            }
            rendererEntries[rendererMaterialIndex] = entry;
            _materialInstance                      = entry;
            _configurationErrorLogged              = false;
            material                               = instanceMaterial;
            return true;
        }


        private bool TryGetSharedMaterial(out Material material)
        {
            material = null;
            if (!meshRenderer)
            {
                return false;
            }

            Material[] materials = meshRenderer.sharedMaterials;
            if (rendererMaterialIndex < 0 || rendererMaterialIndex >= materials.Length)
            {
                if (!_configurationErrorLogged)
                {
                    Debug.LogError($"[LightSource] Material index {rendererMaterialIndex} out of range " +
                                   $"for renderer with {materials.Length} materials on {meshRenderer.name}");
                    _configurationErrorLogged = true;
                }
                return false;
            }

            material = materials[rendererMaterialIndex];
            if (!material)
            {
                return false;
            }

            _configurationErrorLogged = false;
            return true;
        }


        private static void SetRendererEmissionOverride(MeshRenderer renderer, int materialIndex, Color color)
        {
            if (!renderer || materialIndex < 0 || materialIndex >= renderer.sharedMaterials.Length)
            {
                return;
            }

            var propertyBlock = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(propertyBlock, materialIndex);
            #if NWH_HDRP
            propertyBlock.SetColor("_EmissiveColor", color);
            #else
            propertyBlock.SetColor(EmissionColor, color);
            #endif
            renderer.SetPropertyBlock(propertyBlock, materialIndex);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Effects
{
    [CustomPropertyDrawer(typeof(LightSource))]
    public partial class LightSourceDrawer : NUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            drawer.BeginSubsection("Light Source");

            drawer.Field("type");
            if ((LightSource.LightType)drawer.FindProperty("type").enumValueIndex == LightSource.LightType.Light)
            {
                drawer.Field("light");
            }
            else
            {
                drawer.Field("meshRenderer");
                drawer.Field("rendererMaterialIndex");
                drawer.Field("emissionColor");
                drawer.Info(
                    "Make sure to tick 'Emission' under the material settings or otherwise the emissive shader variant will not be included in the build.");
            }

            drawer.EndSubsection();

            drawer.BeginSubsection("Events");
            drawer.Field("onLightTurnedOn");
            drawer.Field("onLightTurnedOff");
            drawer.EndSubsection();

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
