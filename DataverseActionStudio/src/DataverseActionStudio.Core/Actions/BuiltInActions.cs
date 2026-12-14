namespace DataverseActionStudio.Actions
{
    /// <summary>
    /// The catalogue shipped with the tool: the MVP operations (spec §3.1), the business operations of phase 3 and the
    /// utilities of phase 4. Spec items that need verification or aren't feasible are listed but can't be launched.
    /// </summary>
    public static class BuiltInActions
    {
        public static ActionRegistry CreateRegistry()
        {
            var registry = new ActionRegistry();

            // Records
            registry.Register(new ViewRecordAction());
            registry.Register(new CloneRecordAction());
            registry.Register(new SetRecordStateAction());
            registry.Register(new DeleteRecordAction());

            // Security
            registry.Register(new ShareRecordAction());
            registry.Register(new UnshareRecordAction());
            registry.Register(new CheckUserRolesAction());
            registry.Register(new CheckAccessAction());
            registry.Register(new AssignRoleAction());
            registry.Register(new RemoveRoleAction());
            registry.Register(new AddTeamMemberAction());
            registry.Register(new RemoveTeamMemberAction());

            // Relationships
            registry.Register(new AssociateRecordsAction());
            registry.Register(new DisassociateRecordsAction());

            // Calculations
            registry.Register(new RecalculateRollupAction());
            registry.Register(new RecalculateGoalAction());

            // Queues & routing
            registry.Register(new AddToQueueAction());
            registry.Register(new PickQueueItemAction());
            registry.Register(new ReleaseQueueItemAction());
            registry.Register(new RemoveFromQueueAction());
            registry.Register(new QueueItemCountAction());
            registry.Register(new ApplyRoutingRulesAction());

            // Marketing
            registry.Register(new AddListMemberAction());
            registry.Register(new RemoveListMemberAction());
            registry.Register(new CopyListMembersAction());
            registry.Register(new AddListToCampaignAction());

            // Processes
            registry.Register(new QualifyLeadAction());
            registry.Register(new SetProcessAction());

            // Email
            registry.Register(new SendEmailAction());
            registry.Register(new EmailTeamAction());

            // Utilities
            registry.Register(new RecordLinkAction());
            registry.Register(new WhoAmIAction());
            registry.Register(new FetchXmlQueryAction());
            registry.Register(new AuditHistoryAction());
            registry.Register(new CompareRecordsAction());
            registry.Register(new RecordJsonAction());
            registry.Register(new CountRecordsAction());
            registry.Register(new TableDetailsAction());
            registry.Register(new EnvironmentDetailsAction());

            // Roadmap: needs verification or not feasible
            foreach (var planned in RoadmapActions.All()) registry.Register(planned);

            return registry;
        }
    }
}
