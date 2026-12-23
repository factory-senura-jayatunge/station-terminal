using System;
using System.Data;
using System.Data.SqlClient;
using System.Security.Cryptography;
using System.Text;
using StationTerminal.Common;

namespace StationTerminal.Data
{
    /// <summary>Production data in SQL Server; the schema is Sql/schema.sql.</summary>
    public sealed class SqlProductionRepository : IProductionRepository
    {
        private readonly string connectionString;

        public SqlProductionRepository(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new ArgumentException("A connection string is required.", "connectionString");
            }

            this.connectionString = connectionString;
        }

        public WorkOrder FindWorkOrder(string barcode)
        {
            using (var connection = Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT Barcode, SequenceNumber, ProductionNumber, NeedsTime, PartsGroup, Model FROM dbo.WorkOrder WHERE Barcode = @barcode";
                command.Parameters.Add("@barcode", SqlDbType.NVarChar, 64).Value = barcode;
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read())
                    {
                        return null;
                    }

                    return new WorkOrder
                    {
                        Barcode = reader.GetString(0),
                        SequenceNumber = reader.GetString(1),
                        ProductionNumber = reader.GetString(2),
                        NeedsTime = reader.GetDateTime(3),
                        PartsGroup = reader.GetString(4),
                        Model = reader.IsDBNull(5) ? null : reader.GetString(5),
                    };
                }
            }
        }

        public bool HasPermission(string badge, string permission)
        {
            using (var connection = Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT COUNT(*) FROM dbo.WorkerPermission p JOIN dbo.Worker w ON w.Badge = p.Badge WHERE p.Badge = @badge AND p.Permission = @permission AND w.Active = 1";
                command.Parameters.Add("@badge", SqlDbType.NVarChar, 32).Value = badge;
                command.Parameters.Add("@permission", SqlDbType.NVarChar, 64).Value = permission;
                return (int)command.ExecuteScalar() > 0;
            }
        }

        public bool IsValidReleaseCode(string workplace, string code)
        {
            using (var connection = Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT COUNT(*) FROM dbo.ReleaseCode WHERE Workplace = @workplace AND CodeHash = @hash AND (ValidUntilUtc IS NULL OR ValidUntilUtc > SYSUTCDATETIME())";
                command.Parameters.Add("@workplace", SqlDbType.NVarChar, 16).Value = workplace;
                command.Parameters.Add("@hash", SqlDbType.VarBinary, 32).Value = HashReleaseCode(code);
                return (int)command.ExecuteScalar() > 0;
            }
        }

        public void RecordCycle(CycleRecord record)
        {
            using (var connection = Open())
            using (var transaction = connection.BeginTransaction())
            {
                long cycleId;
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = "INSERT INTO dbo.CycleResult (Workplace, StationRevision, OrderBarcode, WorkerBadge, Result, StartedUtc, FinishedUtc) "
                        + "OUTPUT INSERTED.CycleId VALUES (@workplace, @revision, @order, @worker, @result, @started, @finished)";
                    command.Parameters.Add("@workplace", SqlDbType.NVarChar, 16).Value = record.Workplace;
                    command.Parameters.Add("@revision", SqlDbType.Int).Value = record.StationRevision;
                    command.Parameters.Add("@order", SqlDbType.NVarChar, 64).Value = (object)record.OrderBarcode ?? DBNull.Value;
                    command.Parameters.Add("@worker", SqlDbType.NVarChar, 32).Value = (object)record.WorkerBadge ?? DBNull.Value;
                    command.Parameters.Add("@result", SqlDbType.NVarChar, 16).Value = record.Result;
                    command.Parameters.Add("@started", SqlDbType.DateTime2).Value = record.StartedUtc;
                    command.Parameters.Add("@finished", SqlDbType.DateTime2).Value = record.FinishedUtc;
                    cycleId = (long)command.ExecuteScalar();
                }

                var position = 0;
                foreach (var step in record.Steps)
                {
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "INSERT INTO dbo.CycleStep (CycleId, Position, StepId, ActivityType, Status, Message) VALUES (@cycle, @position, @step, @type, @status, @message)";
                        command.Parameters.Add("@cycle", SqlDbType.BigInt).Value = cycleId;
                        command.Parameters.Add("@position", SqlDbType.Int).Value = ++position;
                        command.Parameters.Add("@step", SqlDbType.NVarChar, 64).Value = step.StepId;
                        command.Parameters.Add("@type", SqlDbType.NVarChar, 64).Value = step.ActivityType;
                        command.Parameters.Add("@status", SqlDbType.NVarChar, 16).Value = step.Status;
                        command.Parameters.Add("@message", SqlDbType.NVarChar, 400).Value = (object)Truncate(step.Message, 400) ?? DBNull.Value;
                        command.ExecuteNonQuery();
                    }
                }

                transaction.Commit();
            }
        }

        public void RecordDowntime(DowntimeRecord record)
        {
            using (var connection = Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "INSERT INTO dbo.Downtime (Workplace, OrderBarcode, StartedUtc, ReleasedUtc, ReleaseAttempts) VALUES (@workplace, @order, @started, @released, @attempts)";
                command.Parameters.Add("@workplace", SqlDbType.NVarChar, 16).Value = record.Workplace;
                command.Parameters.Add("@order", SqlDbType.NVarChar, 64).Value = (object)record.OrderBarcode ?? DBNull.Value;
                command.Parameters.Add("@started", SqlDbType.DateTime2).Value = record.StartedUtc;
                command.Parameters.Add("@released", SqlDbType.DateTime2).Value = record.ReleasedUtc;
                command.Parameters.Add("@attempts", SqlDbType.Int).Value = record.ReleaseAttempts;
                command.ExecuteNonQuery();
            }
        }

        /// <summary>SHA-256 of the code as UTF-16, the same bytes as HASHBYTES('SHA2_256', N'code') in SQL Server.</summary>
        public static byte[] HashReleaseCode(string code)
        {
            using (var sha = SHA256.Create())
            {
                return sha.ComputeHash(Encoding.Unicode.GetBytes(code ?? string.Empty));
            }
        }

        private SqlConnection Open()
        {
            var connection = new SqlConnection(connectionString);
            connection.Open();
            return connection;
        }

        private static string Truncate(string text, int length)
        {
            return text == null || text.Length <= length ? text : text.Substring(0, length);
        }
    }
}
