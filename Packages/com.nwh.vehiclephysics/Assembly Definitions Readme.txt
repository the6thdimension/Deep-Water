Assembly definitions

Keep the included .asmdef files when importing or updating this package. Scripts
in Unity's default Assembly-CSharp assembly can use the NWH runtime assemblies
automatically; your project does not need its own assembly definitions.

If your scripts belong to a custom assembly, select its .asmdef and add the
required entries under Assembly Definition References:

  NWH.VehiclePhysics2 - VehicleController and vehicle simulation components.
  NWH.WheelController - WheelController and wheel physics types.
  NWH.Common - Shared vehicle, input, camera and utility types.

Reference each assembly whose types your scripts use. Add NWH.Common.Editor only
to an Editor-only assembly if your editor scripts use its types.

Optional integration samples include their own assembly definitions. Install the
SDK required by the sample and follow its readme. For steering-wheel force
feedback, use the Direct Input FFB Sample and its Unity-DirectInput dependency.

Unity assembly documentation:
https://docs.unity3d.com/6000.0/Documentation/Manual/assembly-definitions-referencing.html
