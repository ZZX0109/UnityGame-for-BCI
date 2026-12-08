# Accepted tracking snapshot isolation

## Change

The tracked-source poller reuses per-hand `HandTrackingFrame` buffers. Previously, `StreamSide.AcceptedFrame` retained the same array references as the latest poll buffer. A frame with a duplicate timestamp was rejected by the freshness gate, but its reused arrays could still overwrite the data returned for the earlier accepted revision.

The provider now copies frame fields and joint arrays into a stream-owned accepted snapshot on acceptance. Those arrays are reused across accepted frames and retained across resets; the segment state remains the authority gate. This preserves the source-to-provider snapshot boundary without allocating new arrays on each steady-state poll.

## Coverage

- Added `RejectedDuplicateTimestamp_DoesNotMutateAcceptedFrameSnapshot` to the existing tracked-source test suite. It checks that a rejected frame can update the latest raw poll buffer while the accepted snapshot remains unchanged.
- Static review and `git diff --check`: passed.
- Unity compilation, the targeted EditMode test, PlayMode tests, runtime scene capture, and XML: not run or produced because the formal scheduler remains `SAFE_STOP`.
- No real optical device was attached; optical tracking and hardware behavior remain unverified.

## Scope

Only `XRHandsPoseProvider` accepted-frame storage and its focused regression test changed. The existing Host → Router → Driver route, channel mapping, wrist behavior, and production branch were not changed.
