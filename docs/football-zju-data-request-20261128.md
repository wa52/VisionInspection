# Zhejiang multiview football footage acquisition

## Current status

2026-11-28: no verified public dataset archive or video download URL was found.
The publisher points to https://www.true-think.com, but its current public
application does not expose a verified dataset download in the inspected
homepage/bundle. A functioning business website is not proof of dataset access.
No private match API, account or guessed video URL was used.

The paper describes 17 short annotated groups and additional long recordings;
neither the complete-match file inventory nor permission for software evaluation
has been established. No Zhejiang videos have been downloaded or tested, and no
accuracy or optimization claim is made. Industrial nodes remain untouched.

## Verified author contacts

The institution-hosted paper lists Wenbin Huang at Bingo@zju.edu.cn and
corresponding author Sailing He at sailing@jorcep.org:
https://ira.lib.polyu.edu.hk/bitstream/10397/105399/1/applsci-13-05361.pdf

Paper DOI: https://doi.org/10.3390/app13095361

## Unsent request draft

To: Bingo@zju.edu.cn
Subject: Request for multiview football video dataset access (Applied Sciences 13, 5361)

Dear Dr Huang,

I would like to request access to the dataset described in "A Novel Dataset for
Multi-View Multi-Player Tracking in Soccer Scenarios" (2023).

The intended use is local software evaluation of football detection and
multicamera tracking, including cross-view duplicate counting, false identity
merges, identity recovery after occlusion, distant-ball detection and processing
latency. Please let us know the applicable terms and whether this use is allowed.

Could you provide a current download link and file inventory for the annotated
multiview sequences, preferably the seven-camera 11-a-side test example, plus
any continuous complete half/full-match recordings available for evaluation?
The separate original camera videos are needed rather than a single stitched
panorama or edited broadcast feed.

Synchronization offsets/timestamps, frame rates, camera calibration, cross-view
player/referee identities and any ball annotations would be especially useful.
Please also clarify which annotations are dense versus sparse and whether the
long recordings include both complete halves without recording gaps.

We will keep the files local and will not redistribute them without permission.
Please specify any additional acknowledgement, licensing or access conditions.

Thank you for your help.

## Next executable step

After the user supplies an authorized download link, download into a new
isolated QA directory, record file hashes, verify actual decoded coverage and
time synchronization, then freeze evaluation truth before running comparisons.
No user credentials or access tokens should be posted in chat. This draft has
not been sent, and no agreement has been accepted on the user's behalf.
