Thank you for purchasing NWH Wheel Controller 3D!

For starters we strongly recommend checking out the documentation at https://nwhcoding.com/WheelController3D/, or the PDF manual included in the package's 'Documentation' folder.
In Unity's Project window, expand Packages > NWH Wheel Controller 3D > Documentation and double-click a PDF to open it.
The asset is complex and getting to know how it works will help down the road.

To get the look of the demo scene as seen in the promotional material make sure the project is on URP (included as a package
dependency) and Linear color space, which is the default on Unity 6000. The demo post-processing is handled through URP's Volume
system and the profile ships with the asset.

Wheel Controller 3D works without NWH Vehicle Physics 2. Its required packages are NWH Common Package, Input System and
Universal Render Pipeline, as listed in Package Manager. Wheel Controller 3D is also included with NWH Vehicle Physics 2.


****** SAMPLES ******
Samples are not imported by default. Import them from Package Manager > In Project > NWH Wheel Controller 3D > Samples.
They are listed under the 'In Project' category in the left sidebar, not under 'My Assets'.

Import NWH Common Package > Common Base Sample first; the Wheel Controller Base Sample uses its shared demo assets.

Then import NWH Wheel Controller 3D > Base Sample and open Scenes/WC3D Main Demo/WC3D Main Demo.unity in the imported sample.


****** SUBSTEPPING ******
WheelControllerManager runs wheel substeps automatically, including when Vehicle Physics 2 is not installed.
The default target is 200 Hz: four wheel substeps at a 0.02-second Fixed Timestep, or four at 1/60 second (240 Hz).


****** REQUIREMENTS ******
Unity 6000 or newer, Universal Render Pipeline.
Vehicle models need [1,1,1] Transform scale. Scale them through the model import settings instead.
NWH.WheelController is the assembly name; NWH.WheelController3D is the C# namespace.


****** SUPPORT ******
Discord: https://discord.gg/ubFBbM8
Email:   nwhcoding@gmail.com
Forum:   https://forum.unity.com/threads/441618/
