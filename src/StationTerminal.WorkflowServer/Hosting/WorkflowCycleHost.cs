using System.Activities;
using System.Activities.Statements;
using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Runtime;

namespace StationTerminal.WorkflowServer.Hosting
{
    /// <summary>One station activity as a Workflow Foundation activity. The cycle state comes from the StationCycle extension.</summary>
    public sealed class ExecuteStationStep : CodeActivity
    {
        public string StepId { get; set; }

        protected override void Execute(CodeActivityContext context)
        {
            context.GetExtension<StationCycle>().ExecuteStep(StepId);
        }
    }

    /// <summary>Turns a station's activity tree into a Workflow Foundation tree: containers become Sequences.</summary>
    public static class StationWorkflowBuilder
    {
        public static Activity Build(StationDefinition station)
        {
            var root = new Sequence { DisplayName = station.Workplace };
            foreach (var node in station.Activities)
            {
                root.Activities.Add(BuildNode(node));
            }

            return root;
        }

        private static Activity BuildNode(ActivityNode node)
        {
            if (!node.Definition.IsContainer)
            {
                return new ExecuteStationStep { StepId = node.Id, DisplayName = node.DisplayTitle };
            }

            var sequence = new Sequence { DisplayName = node.DisplayTitle };
            foreach (var child in node.Children)
            {
                sequence.Activities.Add(BuildNode(child));
            }

            return sequence;
        }
    }

    /// <summary>Runs a cycle on Windows Workflow Foundation. Gives the same result as StationRunner, which tests check.</summary>
    public sealed class WorkflowCycleHost : ICycleRunner
    {
        private readonly ActivityHandlerRegistry handlers;

        public WorkflowCycleHost(ActivityHandlerRegistry handlers = null)
        {
            this.handlers = handlers ?? ActivityHandlerRegistry.CreateDefault();
        }

        public CycleResult RunCycle(StationDefinition station, IOperatorTerminal terminal, IDeviceGateway devices, IProductionRepository repository, ICycleClock clock)
        {
            var cycle = new StationCycle(station, handlers, terminal, devices, repository, clock);
            var invoker = new WorkflowInvoker(StationWorkflowBuilder.Build(station));
            invoker.Extensions.Add(cycle);
            invoker.Invoke();
            return cycle.Complete();
        }
    }
}
