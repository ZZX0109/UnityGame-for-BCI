# R69 iteration history

- Initial compile failed because this Unity/NUnit version does not expose `[NonParallelizable]`; removed the unsupported attribute. The final targeted PlayMode test compiled and passed.
- Initial scene loading raised `InvalidCastException` because the prefab reference used the wrong serialized object ID; changed it to the existing `FirstPersonHands` root GameObject fileID `7496087637423772821`.
- The first wrist seam measurement ran before the router accepted the left provider and read a 1.0796622 m residual. Moved the measurement after provider activation; final left and right residuals are both 0 m.
- The first overlay capture showed one hand because only the left route was active. The final test activates both sides and verifies both renderer groups.
- Early player-camera framing at 55 degrees showed only fingertips; 100 degrees placed a hand too close. Final evidence uses 75 degrees and displays both hands in the lower first-person view.
- Intermediate logs, XML, JSON and screenshots are retained in this worktree as the environment blocked `Remove-Item` operations. The delivery report identifies the final evidence files; only the final XML and final three screenshots are cited as acceptance evidence.
