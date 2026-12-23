using System;
using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;

namespace StationTerminal.Workflow.Runtime
{
    /// <summary>What an activity handler can use during one cycle.</summary>
    public sealed class CycleContext
    {
        public CycleContext(StationDefinition station, IOperatorTerminal terminal, IDeviceGateway devices, IProductionRepository repository, ICycleClock clock)
        {
            if (station == null) throw new ArgumentNullException("station");
            if (terminal == null) throw new ArgumentNullException("terminal");
            if (devices == null) throw new ArgumentNullException("devices");
            if (repository == null) throw new ArgumentNullException("repository");
            if (clock == null) throw new ArgumentNullException("clock");

            Station = station;
            Terminal = terminal;
            Devices = devices;
            Repository = repository;
            Clock = clock;
        }

        public StationDefinition Station { get; private set; }
        public IOperatorTerminal Terminal { get; private set; }
        public IDeviceGateway Devices { get; private set; }
        public IProductionRepository Repository { get; private set; }
        public ICycleClock Clock { get; private set; }

        /// <summary>The scanned work order, null until an order is scanned.</summary>
        public WorkOrder Order { get; set; }

        /// <summary>The badge of the worker who passed a permission check, if any.</summary>
        public string WorkerBadge { get; set; }
    }
}
