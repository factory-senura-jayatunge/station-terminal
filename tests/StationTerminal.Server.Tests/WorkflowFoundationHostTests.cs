using System.Linq;
using StationTerminal.Workflow.Simulation;
using StationTerminal.WorkflowServer.Hosting;
using Xunit;

namespace StationTerminal.Server.Tests
{
    /// <summary>
    /// The Workflow Foundation host runs every simulated cycle exactly like the plain runner, so the
    /// runner can move to .NET 8 without changing behaviour.
    /// </summary>
    public class WorkflowFoundationHostTests
    {
        [Theory]
        [MemberData(nameof(Workplaces))]
        public void SimulatedCyclesRunTheSameOnWorkflowFoundation(string workplace)
        {
            var station = Config.Station(workplace);
            var simulation = Config.Set.Simulations[workplace];

            var onWorkflowFoundation = new CycleReplayer(new WorkflowCycleHost()).Replay(station, simulation);
            var plain = new CycleReplayer().Replay(station, simulation);

            Assert.True(onWorkflowFoundation.Passed, onWorkflowFoundation.Format());
            Assert.Equal(plain.Cycles.Count, onWorkflowFoundation.Cycles.Count);
            for (var i = 0; i < plain.Cycles.Count; i++)
            {
                Assert.Equal(plain.Cycles[i].Result.Outcome, onWorkflowFoundation.Cycles[i].Result.Outcome);
                Assert.Equal(
                    plain.Cycles[i].Result.Steps.Select(s => s.StepId + ":" + s.Status + ":" + s.Message),
                    onWorkflowFoundation.Cycles[i].Result.Steps.Select(s => s.StepId + ":" + s.Status + ":" + s.Message));
            }
        }

        public static System.Collections.Generic.IEnumerable<object[]> Workplaces()
        {
            return Config.Workplaces();
        }
    }
}
