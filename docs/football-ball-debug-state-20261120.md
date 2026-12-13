# Football ball search parameter invalidation

## Scope

Only the football detection plugin and a new regression test are changed.
No deployment to the daily industrial application is performed.

## Root cause

The detector retains its previous global-search frame and ball anchor between
runs. Changing candidate thresholds, NMS, source, refinement enablement,
search interval or motion limit previously retained that state. Re-running
the same upstream cached frame could therefore skip a new global search,
making parameter tuning misleading.

## Change

Invalidate ball temporal state when these parameters change, using the same
reset as disposal and search-mode changes. Keep the loaded inference session
for non-model parameter changes. Setting an unchanged value remains a no-op.

## Verification

Before the fix, the new state regression suite failed seven cases and passed
the unchanged-value case. After the fix, all 27 FootballBall-filtered tests
passed. The affected projects built successfully; scoped diff whitespace
checks passed.

Full regression with the existing model fixture environment enabled passed
655 tests, with zero failures and zero skips. The daily industrial YoloNode.cs
and ByteTrackNode.cs SHA-256 hashes match the previously recorded baseline.

These tests directly seed and inspect temporal fields. They are not a real
video accuracy benchmark and do not establish improved distant-ball recall.
No new model is selected or installed by this change.
