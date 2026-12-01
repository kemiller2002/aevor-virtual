# Handling a research export

Operational control for E7 of DF-AEVOR-2026-0019 (AV-069). The host enforces what code can: only a game master of the room may export, the export is refused (503) until the host sets `Aevor:Research:ExportSalt` (a secret of at least 16 characters, no default), a practice room has none, and research reads are sent with `Cache-Control: no-store`. Where the file goes afterwards is outside the host, so this page is the control. **The owner has not yet named the holders, storage or retention period; the lines marked (owner) are recommendations until they do.**

1. Take an export only as a named game master, from the table, over the host's HTTPS.
2. Save it only to access-controlled private storage (owner: which). Never commit it to any repository, public or private, and never paste it into a chat, ticket or email.
3. Treat it as holding unreviewed personal text: debriefs and flag explanations are the participant's own words and may contain names or personal details (E4). Share excerpts only after a person has read them.
4. Keep it only as long as the study needs it (owner: how long) and delete it, with its copies, when the study ends. A room purge (DF-AEVOR-2026-0012) does not reach an export already taken.
5. Keep the export salt only in the host's secret store. Changing it makes new exports unlinkable to old ones; it does not change what was exported.
6. The participant codes are per room (E1). Do not try to link them across rooms or to display names.
