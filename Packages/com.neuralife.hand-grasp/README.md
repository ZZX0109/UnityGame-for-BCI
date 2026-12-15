# Neuralife Hand Grasp

This embedded Unity 2022.3 package comes from the virtual hand project in the same repository. The eight C# files under `Runtime` and their original Unity GUIDs are kept byte-for-byte. The source directory is `Assets/VirtualHand/Scripts/Runtime/Interaction`. See [upstream.json](Tools~/upstream.json) for the pinned commit and SHA-256 digests.

The host supplies authorized per-finger samples, palm poses and object identities. The package owns contact debounce, grasp transitions, command mapping and joint execution. `GraspGeometryTarget` only projects onto a surface. Keep a single copy of the runtime in a Unity project. Do not install this snapshot alongside the original VirtualHand scripts.

From the host project root run the following commands with Python 3.9+ and Git. The first verifies the local snapshot offline. The second also checks all bytes against the upstream checkout. For a reviewed update append `--update <full-commit>` to the second command and rerun Unity tests. Make algorithm changes in the virtual hand project first.

```powershell
python -B Packages/com.neuralife.hand-grasp/Tools~/sync.py
python -B Packages/com.neuralife.hand-grasp/Tools~/sync.py --repo <virtual-hand-checkout>
```
