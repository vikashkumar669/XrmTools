# XrmTools

XrmToolBox tools for Microsoft Dataverse / Dynamics 365, by Vikash Kumar. Each tool lives in its own folder with its own solution, README and NuGet package.

## Tools

| Tool | What it does | NuGet package | Docs |
|---|---|---|---|
| <img src="ThemeMigrator/src/ThemeMigrator/Resources/icon32.png" width="20"> **Theme Migrator** | Migrates classic and modern (New look) model-driven app themes, with their logos and theme XML, from a source to a target environment, keeping the same GUIDs. Can optionally publish the theme and set it as the default. | `VikashKumar.XrmToolBox.ThemeMigrator` | [README](ThemeMigrator/README.md) |
| <img src="DataQualityStudio/src/DataQualityStudio/Resources/icon32.png" width="20"> **Data Quality Studio** | Dataverse Excel mapping and data quality studio: maps Excel/CSV migration templates to Dataverse columns, validates required fields, data types, choices and lookups, previews the transformed values, reports unmapped columns without stopping, and exports row-level errors with suggested corrections. Mappings are saved as reusable profiles. Read-only: never writes to Dataverse. | `VikashKumar.XrmToolBox.DataQualityStudio` | [README](DataQualityStudio/README.md) |
| <img src="DiagnosticsWorkbench/src/DiagnosticsWorkbench/Resources/icon32.png" width="20"> **Diagnostics Workbench** | Dataverse developer diagnostics: loads plug-in trace logs by date, table, message and plugin type, groups recurring errors by a normalized exception fingerprint, highlights slow and near-timeout steps against configurable thresholds, rebuilds correlation chains, flags step configuration smells, and exports CSV or a self-contained HTML report. Read-only: never writes to Dataverse. | `VikashKumar.XrmToolBox.DiagnosticsWorkbench` | [README](DiagnosticsWorkbench/README.md) |
| <img src="ChartDesignerPro/src/ChartDesignerPro/Resources/icon32.png" width="20"> **Chart Designer Pro** | Chart studio for Dataverse model-driven app charts: browse system and personal charts by table, see what each chart shows in plain words, edit its data and presentation XML, check it with 25 rules including Unified Interface compatibility, import and export chart files, and save changes back safely with a conflict check, a confirmation showing the diff, a backup and a publish of only the chart's table. | `VikashKumar.XrmToolBox.ChartDesignerPro` | [README](ChartDesignerPro/README.md) |
| <img src="DataverseActionStudio/src/DataverseActionStudio/Resources/icon32.png" width="20"> **Dataverse Action Studio** | Guided, safe Dataverse operations on one record: 39 actions across records, security, relationships, calculations, queues, marketing lists, processes, email and utilities, each with a searchable catalogue entry, validation, a review of the exact change and environment, risk-based confirmation (stronger for production-marked connections) and an honest result with redacted diagnostics. | `VikashKumar.XrmToolBox.DataverseActionStudio` | [README](DataverseActionStudio/README.md) |

## Installing
In XrmToolBox, open **Tool Library**, search for the tool name and click **Install**. Tools appear there after their NuGet package has been published and approved by XrmToolBox.

## Repository layout
Every tool is independent: its own folder, solution, NuGet package, version and workflow. Changing or releasing one tool never touches another.
```
ThemeMigrator/                  Theme Migrator
DataQualityStudio/              Data Quality Studio
DiagnosticsWorkbench/           Diagnostics Workbench
ChartDesignerPro/               Chart Designer Pro
DataverseActionStudio/          Dataverse Action Studio
<ToolName>/                     one folder per tool
  <ToolName>.sln
  build/pack.ps1                local build + pack + push
  src/<ToolName>/               plugin project (.NET Framework 4.8) and .nuspec
.github/workflows/              one build/release workflow per tool
                                (theme-migrator.yml, data-quality-studio.yml,
                                diagnostics-workbench.yml,
                                chart-designer-pro.yml,
                                dataverse-action-studio.yml)
```

## Releasing a tool
Each tool has a GitHub Actions workflow that builds and packs it on every change. When a push to `main` carries a new version (or a tag `<ToolName>-v<version>` is pushed), the workflow publishes the package to nuget.org through **Trusted Publishing**, so no API key is stored, and creates a GitHub release. Each tool needs a Trusted Publishing policy on nuget.org for its workflow file. Each tool's README has the full steps.

## License
MIT, unless a tool's folder says otherwise.
