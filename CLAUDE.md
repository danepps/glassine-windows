# Glassine for Windows: notes for agents

This repository is public, and so are its history, workflow logs and uploaded
artifacts: no personal contact details,
account or device identifiers, secrets, real document titles or folder paths,
host names, or other people's details. The rules in the Mac repository's
`CLAUDE.md` (`danepps/glassine`) apply here unchanged.

Working notes are not kept here. They live in the private repository
`danepps/glassine-notes`, cloned next to this one at `../glassine-notes`:

- `HANDOFF.md`: state, decisions and gotchas for every Glassine app. Read it
  before starting, and record Windows work there.
- `reviews/2026-12-22-windows-port-study.md`: the study this app is built
  from, with the owner's decisions and the first experiments to run.

If `../glassine-notes` is missing, clone it:
`gh repo clone danepps/glassine-notes ../glassine-notes`. If that is not
possible, say so before relying on memory of it.

The Mac and iOS apps and the shared Swift package are in `danepps/glassine`
(public). The Mac app is the specification for behaviour here.

## Putting decisions to Dan

Put decisions to Dan one at a time (set 2026-12-31). When several wait for him, ask about one, wait for the answer, then ask the next: what the choice is in plain terms, the options, what you recommend and why, then the question on its own line, marked 'Decision N of M'. A report may say how many decisions are waiting; it does not list them for answering at once. Log each answer in `../glassine-notes/HANDOFF.md` with the date.
