# Rigged hand — Elena FF

Original author: Elena FF (https://sketchfab.com/elenaferfor)
Original model: https://sketchfab.com/3d-models/rigged-hand-eae97cc2a742413cb5338ab942b12c1e
Asset and original Open/Close animation: Creative Commons Attribution-ShareAlike 4.0.
License: https://creativecommons.org/licenses/by-sa/4.0/
Attributed distribution: https://github.com/blechdom/morphazoid/tree/main/assets/gesticulating-hand
Pinned upstream distribution referenced by its README: https://github.com/cadenroberts/TheraHand/tree/36c051b036032740720164120c884ce16a65f162/public/rigged_hand

The downloaded GLB is unmodified; its SHA256 matches the distribution README. Derived model/animation files must keep author/source/license attribution, describe changes, and remain under CC-BY-SA-4.0. Separate project code retains its own license.
Neuralife adapted the original right hand for Unity by mirroring it for the left hand, sampling the original animation into a joint profile, and adding finger spread and pinch poses. The adapted hand assets are also licensed under CC BY-SA 4.0.

Wheelchair adaptation, 2026-12-14. ElenaDriveHands.fbx and ElenaHand_BaseColor.png derive from Game04 e32c5114bd4842391ba8d142b723707bf60b29d5, Assets/VirtualHand/Models/ElenaFF. The texture is copied unchanged. The two fixed poses were sampled from the Elena FF Open/Close animation, with per-finger timing, mirroring, wrist extension, fold smoothing and alignment to the seat controls. Hand derivatives remain CC BY-SA 4.0. Run Blender 5.2 with -b --factory-startup -P Design/Wheelchair/drive_fit.py -- <path to ElenaHand_R.glb> from the project root to regenerate from SeatedStudy.blend.

Desktop hand control adds a radial finger-release shape key to Elena_R, derived from the same grip mesh under CC BY-SA 4.0. The mouse guides approach and closure within a bounded reach. This is a virtual grip, without tracked finger or contact-force input.
