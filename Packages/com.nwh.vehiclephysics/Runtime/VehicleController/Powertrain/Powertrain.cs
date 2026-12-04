// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using System;
using System.Collections.Generic;
using System.Linq;
using NWH.VehiclePhysics2.Powertrain.Wheel;
using NWH.WheelController3D;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace NWH.VehiclePhysics2.Powertrain
{
    /// <summary>
    /// Coordinates the drivetrain from engine to wheels.
    /// </summary>
    /// <remarks>
    /// Components form a directed graph linked by name: engine to clutch to transmission, splitting
    /// through differentials to the wheels. Each contributes its own inertia and losses.
    /// The solver runs two passes per step: angular velocity is queried backward from the wheels to
    /// the engine, then torque is propagated forward from the engine to the wheels.
    /// </remarks>
    /// <seealso cref="EngineComponent"/>
    /// <seealso cref="ClutchComponent"/>
    /// <seealso cref="TransmissionComponent"/>
    /// <seealso cref="DifferentialComponent"/>
    /// <seealso cref="WheelComponent"/>
    /// <seealso cref="PowertrainComponent"/>
    /// <seealso cref="VehicleController"/>
    /// <seealso cref="ManagerVehicleComponent"/>
    [Serializable]
    public partial class Powertrain : ManagerVehicleComponent
    {
        private const float DefaultAxleGroupingTolerance = 0.2f;

        /// <summary>
        /// Clutch component that manages power transmission between engine and transmission.
        /// </summary>
        public ClutchComponent             clutch        = new();

        /// <summary>
        /// List of differential components that distribute torque between outputs (wheels or other differentials).
        /// </summary>
        /// <remarks>
        /// 2WD is a single differential feeding two wheels. AWD is three: a centre differential
        /// splitting to a front and a rear one, each of which splits left/right.
        /// </remarks>
        public List<DifferentialComponent> differentials = new();

        /// <summary>
        /// Engine component that generates rotational power from throttle input.
        /// </summary>
        public EngineComponent             engine        = new();

        /// <summary>
        /// Transmission component that adjusts gear ratios to optimize power delivery.
        /// </summary>
        public TransmissionComponent       transmission  = new();

        /// <summary>
        /// Total number of wheels in the powertrain system.
        /// </summary>
        /// <remarks>
        /// Cached at initialization, so it is 0 or stale in edit mode. Counts every wheel, powered
        /// or not.
        /// </remarks>
        public int                  wheelCount;

        /// <summary>
        /// Total number of wheel groups (axles) in the vehicle.
        /// </summary>
        public int                  wheelGroupCount;

        /// <summary>
        /// List of wheel groups that organize wheels into logical axles for steering, braking, and other control functions.
        /// </summary>
        /// <remarks>
        /// A group carries the steering, brake and handbrake coefficients plus the Ackermann
        /// setting for its axle. Typical car: front (steer 1.0, brake 1.0), rear (steer 0,
        /// brake 0.7, handbrake 1.0). Multi-axle trucks add middle groups in between.
        /// </remarks>
        public List<WheelGroup>     wheelGroups = new();

        /// <summary>
        /// List of all wheel components in the powertrain, ordered front-to-back and left-to-right.
        /// </summary>
        /// <remarks>
        /// Order is by Z (front first) then X (left first), so a 4-wheel car reads FL, FR, RL, RR.
        /// Differential connections and wheel group assignment both rely on that order.
        /// </remarks>
        public List<WheelComponent> wheels      = new();


        public override void VC_Initialize(VehicleController vc)
        {
            base.VC_Initialize(vc);
            wheelCount      = wheels.Count;
            wheelGroupCount = wheelGroups.Count;
            wheelGroups.ForEach(w => w.vc = vc);
            RemoveOutputCycles();
        }


        protected override void VC_Initialize()
        {
            wheelCount      = vehicleController.powertrain.wheels.Count;
            wheelGroupCount = vehicleController.powertrain.wheelGroups.Count;

            wheelGroups.ForEach(w => w.Initialize());

            ReportUnresolvedWheelGroups();
            ReportDuplicateComponentNames();

            // Runs before the components resolve their own links, so a cycle is cleared from the
            // serialized names and the branch resolves as disconnected instead of crashing.
            BreakOutputCycles();

            base.VC_Initialize();
        }


        public override void VC_FixedUpdate(float DeltaTime)
        {
            base.VC_FixedUpdate(DeltaTime);

            // Wheel group Update and powertrain integration both run per substep via
            // VehicleController.OnBeforeSubstep, which is where solid-axle camber needs to be.
        }


        public override void VC_SetDefaults()
        {
            engine.name       = "Engine";
            clutch.name       = "Clutch";
            transmission.name = "Transmission";

            base.VC_SetDefaults();

            var generatedNames = new HashSet<string>(StringComparer.Ordinal)
            {
                engine.name,
                clutch.name,
                transmission.name,
            };

            // Discover once for both setup and FillInWheels: inactive wheels are included, nearby Z positions are
            // grouped into one axle, and each axle is ordered left-to-right.
            List<List<WheelController>> wheelAxles = GetSortedWheelAxles(vehicleController);
            wheels = new List<WheelComponent>();
            List<int> wheelGroupIndices = new();
            for (int axleIndex = 0; axleIndex < wheelAxles.Count; axleIndex++)
            {
                List<WheelController> axle = wheelAxles[axleIndex];
                for (int wheelIndex = 0; wheelIndex < axle.Count; wheelIndex++)
                {
                    WheelController wheelController = axle[wheelIndex];
#if UNITY_EDITOR
                    Debug.Log($"VehicleController setup: Found wheel '{wheelController.transform.name}'");
#endif

                    string requestedName = "Wheel" + wheelController.transform.name;
                    wheels.Add(new WheelComponent
                    {
                        name            = GetUniqueGeneratedName(requestedName, generatedNames),
                        wheelController = wheelController,
                    });
                    wheelGroupIndices.Add(axleIndex);
                }
            }

            if (wheels.Count == 0)
            {
                Debug.LogWarning("No WheelControllers found, skipping powertrain auto-setup.");
                return;
            }

            int groupCount = wheelAxles.Count;

            // Add wheel groups
            wheelGroups = new List<WheelGroup>();
            for (int i = 0; i < groupCount; i++)
            {
                string appendix  = i == 0 ? "Front" : i == groupCount - 1 ? "Rear" : "Middle";
                string groupName = $"{appendix} Axle {i}";
                wheelGroups.Add(new WheelGroup
                {
                    name                 = groupName,
                    brakeCoefficient     = i == 0 || groupCount > 2 ? 1f : 0.7f,
                    handbrakeCoefficient = i == groupCount - 1 ? 1f : 0f,
                    steerCoefficient     = i == 0 ? 1f : i == 1 && groupCount > 2 ? 0.5f : 0f,
                    addAckerman          = true,
                    isSolid              = false,
                });
#if UNITY_EDITOR
                Debug.Log($"VehicleController setup: Creating WheelGroup '{groupName}'");
#endif
            }

            // Add wheels to wheel groups
            for (int i = 0; i < wheels.Count; i++)
            {
                int wheelGroupIndex = wheelGroupIndices[i];
                wheels[i].wheelGroupSelector = new WheelGroupSelector { index = wheelGroupIndex, };
#if UNITY_EDITOR
                Debug.Log($"[Powertrain] Adding '{wheels[i].name}' to '{wheelGroups[wheelGroupIndex].name}'");
#endif
            }

            // Build one differential for each conventional two-wheel axle. Single-wheel or multi-wheel groups need
            // an explicit drive choice (e.g. the rear wheel of a motorcycle), which position alone cannot infer.
            differentials = new List<DifferentialComponent>();
            List<PowertrainComponent> drivenAxleOutputs = new();
            for (int i = 0; i < groupCount; i++)
            {
                WheelGroup           group           = wheelGroups[i];
                List<WheelComponent> belongingWheels = group.FindWheelsBelongingToGroup(ref wheels, i);

                if (belongingWheels.Count != 2)
                {
                    Debug.LogWarning(
                        $"[Powertrain] Skipping automatic drive connection for '{group.name}' because it contains " +
                        $"{belongingWheels.Count} wheel(s). Connect the intended driven wheel(s) manually.");
                    continue;
                }

                string differentialName = GetUniqueGeneratedName(
                    GetDefaultAxleDifferentialName(i, groupCount), generatedNames);
                var differential = new DifferentialComponent { name = differentialName, };

#if UNITY_EDITOR
                Debug.Log($"[Powertrain] Adding '{differential.name}'");
#endif
                differential.Output  = belongingWheels[0];
                differential.OutputB = belongingWheels[1];
                differentials.Add(differential);
                drivenAxleOutputs.Add(differential);
            }

            if (drivenAxleOutputs.Count > 0)
            {
                int centerDifferentialIndex = 0;
                PowertrainComponent root = BuildDefaultDifferentialTree(
                    drivenAxleOutputs, 0, drivenAxleOutputs.Count, ref centerDifferentialIndex, generatedNames);
                transmission.Output = root;
#if UNITY_EDITOR
                Debug.Log($"[Powertrain] Setting transmission output to '{root.name}'");
#endif
            }
            else
            {
                transmission.Output = null;
                Debug.LogWarning(
                    "[Powertrain] Auto-setup found no conventional two-wheel axle to drive. Connect the intended " +
                    "wheel or differential to the transmission manually.");
            }

            FillComponentList();
        }


        private PowertrainComponent BuildDefaultDifferentialTree(IReadOnlyList<PowertrainComponent> outputs,
                                                                  int startIndex, int count,
                                                                  ref int centerDifferentialIndex,
                                                                  HashSet<string> generatedNames)
        {
            if (count == 1)
            {
                return outputs[startIndex];
            }

            int leftCount  = count / 2;
            int rightCount = count - leftCount;
            int currentIndex = centerDifferentialIndex++;
            string requestedName = currentIndex == 0
                                       ? "Center Differential"
                                       : $"Center Differential {currentIndex + 1}";
            var differential = new DifferentialComponent
            {
                name   = GetUniqueGeneratedName(requestedName, generatedNames),
                biasAB = rightCount / (float)count,
            };
            differentials.Add(differential);
            differential.Output = BuildDefaultDifferentialTree(outputs, startIndex, leftCount,
                                                                 ref centerDifferentialIndex, generatedNames);
            differential.OutputB = BuildDefaultDifferentialTree(outputs, startIndex + leftCount, rightCount,
                                                                  ref centerDifferentialIndex, generatedNames);
            return differential;
        }


        private static string GetDefaultAxleDifferentialName(int axleIndex, int axleCount)
        {
            if (axleCount == 1)
            {
                return "Axle Differential";
            }

            if (axleIndex == 0)
            {
                return "Front Differential";
            }

            if (axleIndex == axleCount - 1)
            {
                return "Rear Differential";
            }

            return axleCount == 3 ? "Middle Differential" : $"Middle Differential {axleIndex}";
        }


        private static string GetUniqueGeneratedName(string requestedName, HashSet<string> usedNames)
        {
            if (usedNames.Add(requestedName))
            {
                return requestedName;
            }

            int suffix = 2;
            string candidate;
            do
            {
                candidate = $"{requestedName} {suffix++}";
            }
            while (!usedNames.Add(candidate));

            return candidate;
        }


        public override void VC_Validate(VehicleController vc)
        {
            RemoveOutputCycles();

            base.VC_Validate(vc);

            ReportDuplicateComponentNames();
            BreakOutputCycles();
        }


        /// <summary>
        /// Walks every output subgraph and clears any link that closes a loop.
        /// </summary>
        /// <remarks>
        /// All four solver passes recurse into their outputs unconditionally, so a loop wired in the
        /// inspector (the output dropdown lists upstream components too) recurses until
        /// StackOverflowException, which the CLR cannot catch and which takes the process down with
        /// no log. Links are resolved by name/hash rather than by reference so this works before the
        /// components have resolved their own references.
        /// </remarks>
        public void BreakOutputCycles()
        {
            List<PowertrainComponent> components = Inspector_GetPowertrainComponents();
            HashSet<PowertrainComponent> onPath = new();
            HashSet<PowertrainComponent> walked = new();
            for (int i = 0; i < components.Count; i++)
            {
                WalkOutputs(components[i], components, onPath, walked);
            }
        }


        // -1 is the legitimate "no axle" value. Any other out-of-range index leaves the wheel with no
        // group, so it drops out of steering and group brake distribution without a diagnostic.
        private void ReportUnresolvedWheelGroups()
        {
            for (int i = 0; i < wheels.Count; i++)
            {
                WheelComponent wheel = wheels[i];
                if (wheel == null || wheel.wheelGroupSelector == null)
                {
                    continue;
                }

                int index = wheel.wheelGroupSelector.index;
                if (index == -1 || (index >= 0 && index < wheelGroups.Count))
                {
                    continue;
                }

                Debug.LogError(
                    $"[Powertrain] Wheel '{wheel.name}' selects wheel group index {index}, outside the " +
                    $"{wheelGroups.Count} configured groups. It will not steer and receives no group brake torque.",
                    vehicleController);
            }
        }


        private void ReportDuplicateComponentNames()
        {
            IEnumerable<IGrouping<string, PowertrainComponent>> duplicates = Inspector_GetPowertrainComponents()
               .Where(component => component != null && !string.IsNullOrEmpty(component.name))
               .GroupBy(component => component.name, StringComparer.Ordinal)
               .Where(group => group.Count() > 1);

            foreach (IGrouping<string, PowertrainComponent> duplicate in duplicates)
            {
                Debug.LogError(
                    $"[Powertrain] Component name '{duplicate.Key}' is used {duplicate.Count()} times. " +
                    "Powertrain links require unique names; ambiguous persisted links will be left disconnected.",
                    vehicleController);
            }
        }


        private void WalkOutputs(PowertrainComponent component, List<PowertrainComponent> components,
                                 HashSet<PowertrainComponent> onPath, HashSet<PowertrainComponent> walked)
        {
            if (component == null || walked.Contains(component))
            {
                return;
            }

            onPath.Add(component);

            PowertrainComponent output = FindLinkedComponent(components, component.outputName, component.outputNameHash);
            if (output != null)
            {
                if (onPath.Contains(output))
                {
                    Debug.LogError(
                        $"[Powertrain] Output link '{component.name}' -> '{output.name}' closes a loop in the powertrain" +
                        " graph. Clearing it - the solver would recurse until StackOverflow. Fix the outputs in the inspector.");
                    component.Output = null;
                }
                else
                {
                    WalkOutputs(output, components, onPath, walked);
                }
            }

            if (component is DifferentialComponent differential)
            {
                PowertrainComponent outputB =
                    FindLinkedComponent(components, differential.outputBName, differential.outputBNameHash);
                if (outputB != null)
                {
                    if (onPath.Contains(outputB))
                    {
                        Debug.LogError(
                            $"[Powertrain] Output B link '{differential.name}' -> '{outputB.name}' closes a loop in the" +
                            " powertrain graph. Clearing it - the solver would recurse until StackOverflow.");
                        differential.OutputB = null;
                    }
                    else
                    {
                        WalkOutputs(outputB, components, onPath, walked);
                    }
                }
            }

            onPath.Remove(component);
            walked.Add(component);
        }


        /// <summary>
        /// Resolves a persisted link the same way PowertrainComponent.LoadComponent does: name first,
        /// legacy hash as fallback.
        /// </summary>
        private static PowertrainComponent FindLinkedComponent(List<PowertrainComponent> components, string name,
                                                               int                        nameHash)
        {
            if (!string.IsNullOrEmpty(name))
            {
                PowertrainComponent namedComponent = FindUniqueComponentByName(components, name);
                if (namedComponent != null)
                {
                    return namedComponent;
                }
            }

            if (nameHash == 0)
            {
                return null;
            }

            return FindUniqueComponentByNameHash(components, nameHash);
        }


        private static PowertrainComponent FindUniqueComponentByName(List<PowertrainComponent> components, string name)
        {
            PowertrainComponent match = null;
            for (int i = 0; i < components.Count; i++)
            {
                PowertrainComponent c = components[i];
                if (c == null || c.name != name)
                {
                    continue;
                }

                if (match != null)
                {
                    return null;
                }

                match = c;
            }

            return match;
        }


        private static PowertrainComponent FindUniqueComponentByNameHash(List<PowertrainComponent> components,
                                                                         int nameHash)
        {
            PowertrainComponent match = null;
            for (int i = 0; i < components.Count; i++)
            {
                PowertrainComponent c = components[i];
                if (c == null || c.name.GetHashCode() != nameHash)
                {
                    continue;
                }

                if (match != null)
                {
                    return null;
                }

                match = c;
            }

            return match;
        }


        public override bool VC_Enable(bool calledByParent)
        {
            bool enabled = base.VC_Enable(calledByParent);
            if (enabled)
            {
                RemoveOutputCycles();
            }

            return enabled;
        }


        private void RemoveOutputCycles()
        {
            List<PowertrainComponent> components = Inspector_GetPowertrainComponents();
            HashSet<PowertrainComponent> onPath = new();
            HashSet<PowertrainComponent> visited = new();

            for (int i = 0; i < components.Count; i++)
            {
                PowertrainComponent component = components[i];
                if (component != null && !visited.Contains(component))
                {
                    RemoveOutputCycles(component, components, onPath, visited);
                }
            }
        }


        private void RemoveOutputCycles(PowertrainComponent component, List<PowertrainComponent> components,
                                        HashSet<PowertrainComponent> onPath, HashSet<PowertrainComponent> visited)
        {
            onPath.Add(component);

            PowertrainComponent output = ResolveLink(component.Output, component.outputName,
                                                     component.outputNameHash, components);
            if (output != null)
            {
                if (onPath.Contains(output))
                {
                    Debug.LogError($"[Powertrain] Removing cyclic output '{component.name}' -> '{output.name}'.");
                    ClearOwnedInput(component, output);
                    component.Output = null;
                }
                else if (!visited.Contains(output))
                {
                    RemoveOutputCycles(output, components, onPath, visited);
                }
            }

            if (component is DifferentialComponent differential)
            {
                PowertrainComponent outputB = ResolveLink(differential.OutputB, differential.outputBName,
                                                          differential.outputBNameHash, components);
                if (outputB != null)
                {
                    if (onPath.Contains(outputB))
                    {
                        Debug.LogError($"[Powertrain] Removing cyclic output B '{differential.name}' -> '{outputB.name}'.");
                        ClearOwnedInput(differential, outputB);
                        differential.OutputB = null;
                    }
                    else if (!visited.Contains(outputB))
                    {
                        RemoveOutputCycles(outputB, components, onPath, visited);
                    }
                }
            }

            onPath.Remove(component);
            visited.Add(component);
        }


        private static void ClearOwnedInput(PowertrainComponent owner, PowertrainComponent target)
        {
            bool persistedOwner = target.Input == null &&
                                  ((!string.IsNullOrEmpty(target.inputName) && target.inputName == owner.name) ||
                                   (target.inputNameHash != 0 && target.inputNameHash == owner.name.GetHashCode()));
            if (target.Input == owner || persistedOwner)
            {
                target.Input = null;
            }
        }


        private static PowertrainComponent ResolveLink(PowertrainComponent liveComponent, string componentName,
                                                       int nameHash, List<PowertrainComponent> components)
        {
            if (liveComponent != null)
            {
                return liveComponent;
            }

            for (int i = 0; i < components.Count; i++)
            {
                PowertrainComponent component = components[i];
                if (component != null && !string.IsNullOrEmpty(componentName) && component.name == componentName)
                {
                    return component;
                }
            }

            if (nameHash != 0)
            {
                for (int i = 0; i < components.Count; i++)
                {
                    PowertrainComponent component = components[i];
                    if (component != null && component.name.GetHashCode() == nameHash)
                    {
                        return component;
                    }
                }
            }

            return null;
        }


        /// <summary>
        /// Repairs all powertrain components by resetting their damage values to zero.
        /// </summary>
        public void Repair()
        {
            engine.Damage       = 0;
            clutch.Damage       = 0;
            transmission.Damage = 0;
            differentials.ForEach(diff => diff.Damage = 0);
            wheels.ForEach(wheel =>
            {
                if (wheel == null) return;
                wheel.Damage = 0;
                // Wheel wear used by the physics lives on the WheelController, not on the component.
                if (wheel.wheelController != null)
                {
                    wheel.wheelController.damage = 0f;
                }
            });
        }


        /// <summary>
        /// Gets a list of all powertrain component names for inspector dropdown menus.
        /// </summary>
        /// <returns>List of component names starting with "[none]" followed by engine, clutch, transmission, differentials, and wheels.</returns>
        /// <remarks>
        /// Editor use only: allocates strings on every call.
        /// </remarks>
        public List<string> Inspector_GetPowertrainComponentNames()
        {
            List<string> names = new()
            {
                "[none]",
                engine.name,
                clutch.name,
                transmission.name,
            };
            names.AddRange(differentials.Select(diff => diff.name));
            names.AddRange(wheels.Select(wheel => wheel.name));
            return names;
        }


        /// <summary>
        /// Gets a list of all powertrain component references for inspector operations.
        /// </summary>
        /// <returns>List of PowertrainComponent references with null as the first element, followed by all components.</returns>
        /// <remarks>
        /// The leading null is deliberate: it lines up with the "[none]" entry from
        /// Inspector_GetPowertrainComponentNames so the two lists can be indexed together.
        /// </remarks>
        public List<PowertrainComponent> Inspector_GetPowertrainComponents()
        {
            List<PowertrainComponent> components = new()
            {
                null,
                engine,
                clutch,
                transmission,
            };
            components.AddRange(differentials);
            components.AddRange(wheels);
            return components;
        }


        /// <summary>
        /// Finds a powertrain component by its name hash code.
        /// </summary>
        /// <param name="nameHash">The hash code of the component's name to search for.</param>
        /// <returns>The PowertrainComponent with matching name hash, or null if not found.</returns>
        /// <remarks>
        /// Legacy lookup path for restoring serialized links at initialization.
        /// </remarks>
        public PowertrainComponent Inspector_GetPowertrainComponentFromNameHash(int nameHash)
        {
            return FindUniqueComponentByNameHash(Inspector_GetPowertrainComponents(), nameHash);
        }


        /// <summary>
        /// Finds a powertrain component by its name string.
        /// </summary>
        /// <param name="componentName">Name of the component to search for.</param>
        /// <returns>The PowertrainComponent with matching name, or null if not found.</returns>
        /// <remarks>
        /// Preferred over <see cref="Inspector_GetPowertrainComponentFromNameHash"/> for persisted link
        /// reconstruction since string comparison is stable across Unity versions while string.GetHashCode is not.
        /// </remarks>
        public PowertrainComponent Inspector_GetPowertrainComponentFromName(string componentName)
        {
            if (string.IsNullOrEmpty(componentName))
            {
                return null;
            }

            return FindUniqueComponentByName(Inspector_GetPowertrainComponents(), componentName);
        }


        /// <summary>
        /// Gets all WheelController components from the vehicle and sorts them in standard order.
        /// </summary>
        /// <param name="vehicleController">The vehicle controller to search for wheel controllers.</param>
        /// <returns>List of WheelController components sorted front-to-back (Z descending) then left-to-right (X ascending).</returns>
        /// <remarks>
        /// Sorted by local Z (front first) then local X (left first), giving FL, FR, RL, RR on a
        /// 4-wheel car. Differential connections and wheel group assignment depend on that order.
        /// </remarks>
        public static List<WheelController> GetSortedWheels(VehicleController vehicleController)
        {
            return GetSortedWheelAxles(vehicleController).SelectMany(axle => axle).ToList();
        }


        private static List<List<WheelController>> GetSortedWheelAxles(VehicleController vehicleController)
        {
            List<WheelController> discoveredWheels = vehicleController
               .GetComponentsInChildren<WheelController>(true)
               .OrderByDescending(wheel => wheel.transform.localPosition.z)
               .ToList();
            var axles = new List<List<WheelController>>();
            float previousWheelZ = 0f;
            for (int i = 0; i < discoveredWheels.Count; i++)
            {
                WheelController wheel = discoveredWheels[i];
                float wheelZ = wheel.transform.localPosition.z;
                if (i == 0 || WheelMathUtility.Abs(wheelZ - previousWheelZ) > DefaultAxleGroupingTolerance)
                {
                    axles.Add(new List<WheelController>());
                }

                axles[axles.Count - 1].Add(wheel);
                previousWheelZ = wheelZ;
            }

            for (int i = 0; i < axles.Count; i++)
            {
                axles[i] = axles[i]
                   .OrderBy(wheel => wheel.transform.localPosition.x)
                   .ThenBy(wheel => wheel.transform.name, StringComparer.Ordinal)
                   .ToList();
            }

            return axles;
        }


        /// <summary>
        /// Automatically finds and assigns WheelController components to the powertrain's wheel list.
        /// </summary>
        /// <remarks>
        /// Sorts the hierarchy's WheelControllers front-to-back, left-to-right and drops them into
        /// the existing wheel slots. Warns if the counts do not match.
        /// </remarks>
        public void FillInWheels()
        {
            List<WheelController> wheelControllers = GetSortedWheels(vehicleController);

            // Bound by the list, not wheelCount: that field is only written during initialization,
            // so in edit mode it can be 0 or stale and nothing would get assigned.
            if (wheelControllers.Count != wheels.Count)
            {
                Debug.LogWarning(
                    $"Wheel count mismatch: {wheelControllers.Count} controllers vs {vehicleController.powertrain.wheels.Count} wheels");
            }

            int count = Math.Min(wheels.Count, wheelControllers.Count);
            for (int i = 0; i < count; i++)
            {
                wheels[i].wheelController = wheelControllers[i];
            }
        }


        protected override void FillComponentList()
        {
            _components = new List<VehicleComponent>
            {
                engine,
                clutch,
                transmission,
            };
            _components.AddRange(differentials);
            _components.AddRange(wheels);
        }
    }
}

#if UNITY_EDITOR
namespace NWH.VehiclePhysics2.Powertrain
{
    [CustomPropertyDrawer(typeof(Powertrain))]
    public partial class PowertrainDrawer : ComponentNUIPropertyDrawer
    {
        public override bool OnNUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!base.OnNUI(position, property, label))
            {
                return false;
            }

            VehicleController vehicleController = property.serializedObject.targetObject as VehicleController;
            if (!vehicleController)
            {
                return false;
            }

            int powertrainTab = drawer.HorizontalToolbar("powertrainTab",
                                                         new[]
                                                         {
                                                             "Engine", "Clutch", "Transmission", "Differentials",
                                                             "Wheels", "Wheel Groups",
                                                         }, true, true);

            switch (powertrainTab)
            {
                case 0:
                    drawer.Property("engine");
                    break;
                case 1:
                    drawer.Property("clutch");
                    break;
                case 2:
                    drawer.Property("transmission");
                    break;
                case 3:
                    drawer.ReorderableList("differentials", null, true, true, null, 5f);
                    break;
                case 4:
                    drawer.Space(3);
                    drawer.Info(
                        "Wheels must be added in left to right, front to back order. E.g.: FrontLeft, FrontRight, RearLeft, RearRight.",
                        MessageType.Warning);

                    if (drawer.Button("Fill In Wheels"))
                    {
                        Undo.RecordObject(vehicleController, "Assigned wheels to powertrain");
                        vehicleController.powertrain.FillInWheels();
                        EditorUtility.SetDirty(vehicleController);
                    }

                    drawer.ReorderableList("wheels", null, true, true, null, 5f);
                    break;
                case 5:
                    drawer.ReorderableList("wheelGroups", null, true, true, null, 5f);
                    break;
            }

            drawer.EndProperty();
            return true;
        }
    }
}

#endif
