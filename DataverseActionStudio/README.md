# Dataverse Action Studio

XrmToolBox tool for guided, safe, single-record Dataverse operations. Every action follows the same flow:
**find the action → pick the record → validate → review the exact change and the environment → confirm → inspect the result.**

| | |
|---|---|
| **NuGet package** | `VikashKumar.XrmToolBox.DataverseActionStudio` |
| **Current version** | 1.2026.12.1 (first release) |
| **Install** | XrmToolBox → Tool Library → search "Dataverse Action Studio" |

> 39 actions run end to end: records (view, clone, set state, delete), security (share, unshare,
> roles and teams, check access, assign/remove role, add/remove team member), relationships, calculations (rollup,
> goal), queues (add, pick, release, remove, count, routing rules), marketing lists, processes (qualify lead, business
> process flow), email (send, email a team) and utilities (record link, who am I, FetchXML query, audit history,
> compare records, record as JSON, count records, table details, environment details). Spec items that need verification
> or aren't feasible (geocode, text/JSON functions, encryption, initiating user, bulk) are listed in the catalogue but
> can't be launched. See [docs/FeasibilityMatrix.md](docs/FeasibilityMatrix.md) for each action's API approach,
> limitations and live-test record.

## Using it
1. Connect to an environment in XrmToolBox and open **Dataverse Action Studio**.
2. Search the catalogue (by name, purpose or wording such as "copy" or "permission") or filter by category.
   The panel on the right shows each action's purpose, requirements, limitations, platform support and API.
3. **Open action**, fill in its inputs (the record picker searches by primary name or accepts a pasted ID), then **Next: Review**.
4. The review shows exactly what will run, the validation checks and the environment. Risky actions need a tick box or a
   typed confirmation before **Confirm and execute** is enabled.
5. The result shows the real Dataverse outcome (Succeeded, Failed, Outcome unknown, Cancelled), steps, details and
   redacted technical diagnostics. Export a report, copy diagnostics, or run again.

**Production environments:** tick **Production environment** on the toolbar to mark the current connection (saved per
connection). Changes in a production-marked environment need a stronger confirmation. Nothing is guessed from names or URLs.

**History:** operations of the current session are listed under *Recent operations* and can be exported as CSV. Nothing is
persisted between sessions, and secrets (passwords, client secrets, tokens) are masked in all diagnostics.

## Confirmation rules
| Risk | Examples | Normal environment | Production-marked |
|---|---|---|---|
| Low | View record, role inspection | Run after validation | Same |
| Medium | Clone, associate, set state | Review, one click | Tick box |
| High | Share, unshare | Tick box | Tick box + type the environment name |
| Destructive | Delete | Tick box + type `DELETE` | Tick box + type the environment name |

## Building
Requirements: Visual Studio 2022+ or the .NET SDK, .NET Framework 4.8.

```powershell
dotnet build DataverseActionStudio.sln
dotnet run --project tests\DataverseActionStudio.Tests
```

A Debug build copies `DataverseActionStudio.dll` to `%APPDATA%\MscrmTools\XrmToolBox\Plugins` (close XrmToolBox first,
or pass `-p:CopyToXrmToolBox=false`). `build\pack.ps1` runs the tests, builds Release and creates the NuGet package.

## Releasing to the XrmToolBox Tool Library
This works the same way as the other tools in this repo. The Tool Library is fed from nuget.org; the package puts
`XrmToolBox` first in its tags, ships the DLL under `lib\net48\Plugins\` and depends on the `XrmToolBox` package.

**One-time setup:** on nuget.org, *Account → Trusted Publishing*, add a policy for owner `VikashKumar0491`, repository
`vikashkumar669/XrmTools`, workflow file `dataverse-action-studio.yml`, package `VikashKumar.XrmToolBox.DataverseActionStudio`.

**Release:** bump the version in both `src/DataverseActionStudio/DataverseActionStudio.csproj` and
`src/DataverseActionStudio/DataverseActionStudio.nuspec` (format `1.YYYY.M.rev`), update `<releaseNotes>`, then push to
`main`. When the version isn't on nuget.org yet, `.github/workflows/dataverse-action-studio.yml` runs the tests, builds,
packs, checks the package layout, publishes through Trusted Publishing and creates the GitHub release
`DataverseActionStudio-v<version>`. Other pushes only test, build and pack. From a PC instead:
`.\build\pack.ps1 -Push -ApiKey <key>`.

**First release only:** once the package is listed on nuget.org, submit `VikashKumar.XrmToolBox.DataverseActionStudio` on
https://www.xrmtoolbox.com; after approval it appears in the Tool Library.

## Layout
```
src/DataverseActionStudio/        XrmToolBox plugin (net48): entry point, WinForms views, Dataverse adapter (Data/)
src/DataverseActionStudio.Core/   application core, no SDK/WinForms dependency; compiled into the plugin DLL
  Actions/     action contract (IDataverseAction), registry, built-in catalogue, View Record
  Validation/  validation results and the shared pipeline
  Execution/   results, safety policy, execution coordinator
  Flow/        guided-flow state (OperationWizard)
  Reporting/   session history, redaction, text/CSV reports
tests/DataverseActionStudio.Tests/ dependency-free console test runner
docs/          architecture and feasibility matrix
```

See [docs/Architecture.md](docs/Architecture.md) for how to add an action.

## License
MIT
