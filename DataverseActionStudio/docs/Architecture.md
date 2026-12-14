# Architecture

```
XrmToolBox plugin (thin UI)      DataverseActionStudioControl + Views/CatalogueView, Views/WizardView
        │
Application core (testable)      ActionRegistry · IDataverseAction · ValidationPipeline · SafetyPolicy
        │                         ExecutionCoordinator · OperationWizard · ExecutionHistory · Redactor · ReportWriter
        │
Dataverse adapter                Data/DataverseServices.cs: DataverseMetadataService, DataverseRecordService, SdkCall
        │
XrmToolBox connection / Dataverse SDK
```

## Guided flow
`OperationWizard` holds the state: **Catalogue → Configure → Review → Result**. The UI only renders the current step.
- Only launchable actions open (implemented and Supported / Supported with limitations).
- Review is reached only with a passing validation of the *current* inputs. Each input change bumps `InputsVersion`, and a
  validation that finishes for an older version is ignored.
- Back from review keeps inputs. A connection change clears them. Changing a table clears records chosen for the old table.

## Validation
`ValidationPipeline.RunAsync` runs the shared checks (connection, launchability, required inputs, record/table match) and,
only if they pass, the action's own `ValidateAsync`. A check that throws becomes an error ("could not be completed"),
never a silent pass. Validation is advisory: Dataverse authorization is authoritative.

## Execution and outcomes
`ExecutionCoordinator.ExecuteAsync` refuses to run without a passing validation, then maps what happens:

| What happened | Outcome |
|---|---|
| Action returned a result | that result (Succeeded only if the action said so) |
| `DataverseOperationException` (SDK fault) | Failed, with error code, likely cause and guidance |
| `OutcomeUnknownException` / `TimeoutException` | Outcome unknown: check the target before retrying |
| Cancellation | Cancelled: a sent request is not rolled back |
| Anything else / null result | Failed |

Retry guidance comes from the action's `RetryPolicy` (Safe, VerifyFirst, Never). Technical details are redacted and
each run is added to the session `ExecutionHistory`.

The adapter's `SdkCall.Run(call, hasSideEffects)` translates SDK exceptions: faults become `DataverseOperationException`;
timeouts and communication errors become `OutcomeUnknownException` for writes and a failure for reads.

## Adding an action
1. Create a class deriving from `ActionBase` in `Core/Actions` (see `ViewRecordAction`): Id, Name, Category, Description,
   Keywords, RiskLevel, IsDestructive, SupportStatus, Prerequisites, Limitations, ApiApproach, Inputs, RetryPolicy,
   DocumentationUri.
2. Declare inputs with `InputField` (Text, Table, Record, Choice, Boolean). Record inputs name their table input
   (`TableInputKey`); the form, record picker and shared validation come for free.
3. Implement `ValidateAsync` for action-specific checks and `ExecuteAsync` for the operation, using services from
   `ActionContext.Services`. Add a service interface in `Core/Abstractions` and its SDK implementation in `Data/` when
   the action needs a new Dataverse call; wrap writes in `SdkCall.Run(..., hasSideEffects: true)`.
4. Override `BuildReview` / `DescribeTarget` when the default (every input) isn't the clearest summary.
5. Register it in `BuiltInActions` (replacing its `PlannedAction` entry) and add unit tests with fakes.
6. Complete the feasibility checklist in [FeasibilityMatrix.md](FeasibilityMatrix.md) before marking it Supported.
