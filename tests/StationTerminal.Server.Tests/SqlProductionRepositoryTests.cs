using System;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using StationTerminal.Common;
using StationTerminal.Data;
using Xunit;

namespace StationTerminal.Server.Tests
{
    /// <summary>
    /// Runs against a throwaway database on the SQL Server named by STATION_TERMINAL_TEST_SQL
    /// (for example "Server=(localdb)\MSSQLLocalDB;Integrated Security=true"). Skipped without it.
    /// </summary>
    public sealed class SqlProductionRepositoryTests : IDisposable
    {
        private readonly string server = Environment.GetEnvironmentVariable("STATION_TERMINAL_TEST_SQL");
        private readonly string database = "station_terminal_test_" + Guid.NewGuid().ToString("N");
        private string connectionString;

        [SkippableFact]
        public void ReadsOrdersPermissionsAndReleaseCodesAndRecordsCycles()
        {
            Skip.If(string.IsNullOrWhiteSpace(server), "Set STATION_TERMINAL_TEST_SQL to run the SQL Server tests.");
            CreateDatabase();
            Execute("INSERT INTO dbo.WorkOrder VALUES (N'WO40012345-1563_FSL', N'000000000004001001', N'40012345', '2026-12-23T06:10:00', N'1563_FSL', N'Front seat left, fabric')");
            Execute("INSERT INTO dbo.Worker (Badge, Name) VALUES (N'B-1001', N'Assembler'), (N'B-1003', N'Former assembler')");
            Execute("UPDATE dbo.Worker SET Active = 0 WHERE Badge = N'B-1003'");
            Execute("INSERT INTO dbo.WorkerPermission VALUES (N'B-1001', N'quality-release'), (N'B-1003', N'quality-release')");
            Execute("INSERT INTO dbo.ReleaseCode (Workplace, CodeHash) VALUES (N'OP9000', HASHBYTES('SHA2_256', N'4711'))");
            Execute("INSERT INTO dbo.ReleaseCode (Workplace, CodeHash, ValidUntilUtc) VALUES (N'OP9000', HASHBYTES('SHA2_256', N'1999'), '2000-01-01')");

            var repository = new SqlProductionRepository(connectionString);
            Assert.Equal("1563_FSL", repository.FindWorkOrder("WO40012345-1563_FSL").PartsGroup);
            Assert.Null(repository.FindWorkOrder("WO00000000-0000_FSL"));
            Assert.True(repository.HasPermission("B-1001", "quality-release"));
            Assert.False(repository.HasPermission("B-1003", "quality-release"));
            Assert.True(repository.IsValidReleaseCode("OP9000", "4711"));
            Assert.False(repository.IsValidReleaseCode("OP9000", "1999"));
            Assert.False(repository.IsValidReleaseCode("OP9100", "4711"));

            var record = new CycleRecord { Workplace = "OP9000", StationRevision = 1, OrderBarcode = "WO40012345-1563_FSL", Result = "IO", StartedUtc = DateTime.UtcNow, FinishedUtc = DateTime.UtcNow };
            record.Steps.Add(new StepRecord { StepId = "scan-order", ActivityType = "ScanWorkOrder", Status = "Ok", Message = "ok" });
            record.Steps.Add(new StepRecord { StepId = "release", ActivityType = "ReleasePart", Status = "Ok" });
            repository.RecordCycle(record);
            repository.RecordDowntime(new DowntimeRecord { Workplace = "OP9000", StartedUtc = DateTime.UtcNow, ReleasedUtc = DateTime.UtcNow, ReleaseAttempts = 2 });

            Assert.Equal(2, Scalar("SELECT COUNT(*) FROM dbo.CycleStep"));
            Assert.Equal(1, Scalar("SELECT COUNT(*) FROM dbo.Downtime WHERE ReleaseAttempts = 2"));
        }

        [Fact]
        public void ReleaseCodeHashMatchesSqlServerHashBytes()
        {
            // SELECT HASHBYTES('SHA2_256', N'4711') on SQL Server returns this value.
            const string expected = "3C962EA6511DD0C6D868961FB973DA96F860F712D709C6E685AAED7DC8763EFF";
            var actual = BitConverter.ToString(SqlProductionRepository.HashReleaseCode("4711")).Replace("-", string.Empty);
            Assert.Equal(expected, actual);
        }

        public void Dispose()
        {
            if (connectionString == null)
            {
                return;
            }

            SqlConnection.ClearAllPools();
            using (var connection = new SqlConnection(server))
            using (var command = connection.CreateCommand())
            {
                connection.Open();
                command.CommandText = "ALTER DATABASE [" + database + "] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [" + database + "]";
                command.ExecuteNonQuery();
            }
        }

        private void CreateDatabase()
        {
            using (var connection = new SqlConnection(server))
            using (var command = connection.CreateCommand())
            {
                connection.Open();
                command.CommandText = "CREATE DATABASE [" + database + "]";
                command.ExecuteNonQuery();
            }

            connectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = database }.ConnectionString;
            var schema = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Sql", "schema.sql"));
            foreach (var batch in Regex.Split(schema, @"^\s*GO\s*$", RegexOptions.Multiline).Where(b => b.Trim().Length > 0))
            {
                Execute(batch);
            }
        }

        private void Execute(string sql)
        {
            using (var connection = new SqlConnection(connectionString))
            using (var command = connection.CreateCommand())
            {
                connection.Open();
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
        }

        private int Scalar(string sql)
        {
            using (var connection = new SqlConnection(connectionString))
            using (var command = connection.CreateCommand())
            {
                connection.Open();
                command.CommandText = sql;
                return (int)command.ExecuteScalar();
            }
        }
    }
}
