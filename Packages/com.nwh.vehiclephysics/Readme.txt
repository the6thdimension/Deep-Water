Thank you for purchasing NWH Vehicle Physics 2!

For starters we strongly recommend checking out the documentation at https://nwhcoding.com/VehiclePhysics/, or the PDF manual included in the package's 'Documentation' folder.
In Unity's Project window, expand Packages > NWH Vehicle Physics 2 > Documentation and double-click a PDF to open it.
The asset is complex and getting to know how it works will help down the road.

To get the look of the demo scene as seen in the promotional material make sure the project is on URP (included as a package
dependency) and Linear color space, which is the default on Unity 6000. The demo post-processing is handled through URP's Volume
system and the profile ships with the asset.


****** SAMPLES ******
Samples are not imported by default. Import them from Package Manager > In Project > NWH Vehicle Physics 2 > Samples.
They are listed under the 'In Project' category in the left sidebar, not under 'My Assets'.

Import order matters:
  1. NWH Common Package > Common Base Sample - required by every NWH package sample.
  2. NWH Vehicle Physics 2 > Base Sample - required by the Mobile, Multiplayer, FFB and HDRP samples.


****** REQUIREMENTS ******
Unity 6000 or newer, Universal Render Pipeline.
Physics settings: Fixed Timestep 0.01667s, Velocity Solver Iterations 12 or more, Position Solver Iterations 8 or more.
Vehicle models need [1,1,1] Transform scale. Scale them through the model import settings instead.
HDRP materials are available through the HDRP Materials Sample.


****** SUPPORT ******
Discord: https://discord.gg/ubFBbM8
Email:   nwhcoding@gmail.com
Forum:   https://forum.unity.com/threads/863188/
