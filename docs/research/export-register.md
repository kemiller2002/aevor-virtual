# The export register and custody of research exports

Procedure and controls for DF-AEVOR-2026-0019 item 8 (owner decision, 2026-12-01). The 90-day period is a project policy decision, not a legal requirement.

## Custody

- **Kevin Miller is the initial export custodian.** No other detail about the custodian is recorded anywhere.
- Any additional holder must be designated individually, with a stated purpose, and **disclosed in the participant statement before receiving access**. The register records each holder and purpose (`AddHolder`); the disclosure before access is a step a person takes and the repository cannot check.

## Where an export lives

- Keep an identifiable or pseudonymous export only in the designated encrypted, access-controlled project location. The custodian records that location (`Aevor:Research:ExportDestination`) and how long its backups last (`Aevor:Research:BackupLifecycle`) before any real export runs.
- **Never** put participant data in GitHub (repository, branch, issue, pull request or attachment), email, chat or ordinary CI artifacts. A test (`ExportGuardTests`) fails the build if a file shaped like an export, its CSV summaries or a participant code is committed; it cannot see email or attachments, which remain this procedure's rule.
- Test and development use **synthetic fixtures only**.

## The gate

Real participant export is **disabled** until the custodian has recorded the storage destination, the backup lifecycle and the register file (`Aevor:Research:RegisterPath`). Until then the export endpoint answers `503 AEVOR.RESEARCH.EXPORT_DESTINATION_UNRECORDED`, naming the missing settings. The host still starts; summary, timing and review are unaffected. Tests use synthetic values for all three.

## The register

One entry per export, written when the export is produced, kept in the register file on the host (restricted, never in the repository):

| Field | Meaning |
| --- | --- |
| export id | opaque id returned with the export |
| custodian | Kevin Miller |
| holders | each additional holder and their purpose |
| created / expires | creation time; expiry is **creation + 90 days** |
| location | where the custodian says the copy is kept |
| deletion confirmation | when the custodian confirmed the export and its derived copies are deleted |
| derived copies | each copy made from the export, with its location; **it expires with the original** |
| contributors | salted keys of the participants in it and the scopes they contributed under (not seat ids, room ids or export codes) |
| withdrawals | withdrawals that reach it and what was done |

The custodian (bearer token `Aevor:Research:CustodianToken`) reads the register at `GET /api/research/register`, which marks an export **overdue** when it is past expiry and not confirmed deleted, and records actions at `POST /api/research/register/{id}`: set the location, add a holder, add or delete a derived copy, confirm deletion, record a withdrawal outcome.

## Withdrawal

When a participant narrows their consent in any room of the family, every register entry that holds them and has not been deleted records a pending withdrawal. The custodian identifies the controlled copies, deletes or regenerates each, and records the outcome (`Deleted`, `Regenerated` or `NotHeld`). A later export is produced under the consent that then stands, so it does not contain them. The register shows unresolved withdrawals until each has an outcome.

## Limits, stated plainly

- **Backups.** A backup of the storage location is deleted on that location's own schedule, which the custodian records as the backup lifecycle. Deleting an export does not delete earlier backups; they expire under that lifecycle.
- **Recall.** A result already shared, such as a figure in a report or a screenshot, cannot be recalled by this system. Withdrawal removes the participant from controlled copies and from later exports only.
- **What the host cannot enforce.** Where a person saves a file, whether they copy it, and email or issue attachments are outside the host. This page and the participant statement are the control.
- The register file is itself restricted data (it names holders); keep it with the exports, not in the repository.
