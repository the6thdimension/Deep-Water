Assembly definitions

Keep the included .asmdef files when importing or updating this package. Scripts
in Unity's default Assembly-CSharp assembly can use the NWH runtime assemblies
automatically; your project does not need its own assembly definitions.

If your scripts belong to a custom assembly, select its .asmdef and add the
required entries under Assembly Definition References:

  NWH.WheelController - WheelController and wheel physics types.
  NWH.Common - Shared vehicle, input, camera and utility types.

Reference each assembly whose types your scripts use. Add NWH.Common.Editor only
to an Editor-only assembly if your editor scripts use its types.

Import Base Sample from the package's Samples section in Package Manager, along
with Common Base Sample from NWH Common. Unity copies samples into Assets; the
Base Sample scripts compile into Assembly-CSharp unless a parent folder contains
a custom assembly definition. The Samples~ folder is ignored until import.

Unity assembly documentation:
https://docs.unity3d.com/6000.0/Documentation/Manual/assembly-definitions-referencing.html
