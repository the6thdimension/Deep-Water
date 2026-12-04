// ╔════════════════════════════════════════════════════════════════╗
// ║    Copyright © 2025 NWH Coding d.o.o.  All rights reserved.    ║
// ║    Licensed under Unity Asset Store Terms of Service:          ║
// ║        https://unity.com/legal/as-terms                        ║
// ║    Use permitted only in compliance with the License.          ║
// ║    Distributed "AS IS", without warranty of any kind.          ║
// ╚════════════════════════════════════════════════════════════════╝

#region

using UnityEngine;
#if UNITY_EDITOR
using NWH.NUI;
using UnityEditor;
#endif

#endregion

namespace NWH.Common.Input
{
    /// <summary>
    /// Scene input provider for Unity's new Input System.
    /// Reads camera controls and scene navigation input.
    /// </summary>
    public class InputSystemSceneInputProvider : SceneInputProviderBase
    {
        [System.NonSerialized]
        public  SceneInputActions sceneInputActions;
        private bool              _panningModifier;

        private bool _rotationModifier;


        public override void Awake()
        {
            base.Awake();

            sceneInputActions = new SceneInputActions();
            sceneInputActions.Enable();

            sceneInputActions.CameraControls.CameraRotationModifier.started  += ctx => _rotationModifier = true;
            sceneInputActions.CameraControls.CameraRotationModifier.canceled += ctx => _rotationModifier = false;

            sceneInputActions.CameraControls.CameraPanningModifier.started  += ctx => _panningModifier = true;
            sceneInputActions.CameraControls.CameraPanningModifier.canceled += ctx => _panningModifier = false;
        }


        public override void OnDestroy()
        {
            base.OnDestroy();

            if (sceneInputActions != null)
            {
                sceneInputActions.Disable();
                sceneInputActions.Dispose();
                sceneInputActions = null;
            }
        }


        public override bool ChangeCamera()
        {
            return sceneInputActions.CameraControls.ChangeCamera.triggered;
        }


        public override Vector2 CameraRotation()
        {
            return sceneInputActions.CameraControls.CameraRotation.ReadValue<Vector2>();
        }


        public override Vector2 CameraPanning()
        {
            return sceneInputActions.CameraControls.CameraPanning.ReadValue<Vector2>();
        }


        public override bool CameraRotationModifier()
        {
            return _rotationModifier || !requireCameraRotationModifier;
        }


        public override bool CameraPanningModifier()
        {
            return _panningModifier || !requireCameraPanningModifier;
        }


        public override float CameraZoom()
        {
            // Mouse scroll reports 120 per notch, so its binding carries Scale(0.01) to match what the
            // Input Manager provider returns for the same wheel. Scaling here instead would also divide
            // the gamepad d-pad composite, which does not have the 120 device scale.
            return sceneInputActions.CameraControls.CameraZoom.ReadValue<float>();
        }


        public override bool ChangeVehicle()
        {
            return sceneInputActions.SceneControls.ChangeVehicle.triggered;
        }


        public override Vector2 CharacterMovement()
        {
            return sceneInputActions.SceneControls.FPSMovement.ReadValue<Vector2>();
        }


        public override bool ToggleGUI()
        {
            return sceneInputActions.SceneControls.ToggleGUI.triggered;
        }
    }
}

#if UNITY_EDITOR

namespace NWH.Common.Input
{
    [CustomEditor(typeof(InputSystemSceneInputProvider))]
    public class InputSystemSceneInputProviderEditor : NUIEditor
    {
        public override bool OnInspectorNUI()
        {
            if (!base.OnInspectorNUI())
            {
                return false;
            }

            drawer.Info("Input settings for Unity's new input system can be changed by modifying 'SceneInputActions' " +
                        "file (double click on it to open).");

            drawer.Field("requireCameraRotationModifier");
            drawer.Field("requireCameraPanningModifier");

            drawer.EndEditor(this);
            return true;
        }


        public override bool UseDefaultMargins()
        {
            return false;
        }
    }
}

#endif
