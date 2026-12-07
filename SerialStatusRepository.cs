using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Threading.Tasks;

namespace Serial_Status_Check
{
    public class SerialStatusRepository
    {
        private readonly string _connectionString;

        public SerialStatusRepository(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("ConnectionStrings:SerialStatusDb is missing from configuration");

            _connectionString = connectionString;
        }

        public async Task<List<SerialStatusRow>> GetRowsAsync()
        {
            const string sql = @"
                SELECT Id, OltType, SerialNumber, oltName, shelfNO, cardNO, portNO, ontNO
                FROM dbo.Serial_Status_Check
                WHERE SerialNumber IS NOT NULL
                  AND (OperStatus IS NULL OR LastChange IS NULL)";

            var rows = new List<SerialStatusRow>();

            using (var conn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.CommandType = CommandType.Text;
                cmd.CommandTimeout = 120;
                await conn.OpenAsync();

                using (SqlDataReader reader = await cmd.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        rows.Add(new SerialStatusRow
                        {
                            Id = reader.GetInt32(reader.GetOrdinal("Id")),
                            OltType = ReadString(reader, "OltType"),
                            SerialNumber = ReadString(reader, "SerialNumber"),
                            OltName = ReadString(reader, "oltName"),
                            ShelfNO = ReadInt(reader, "shelfNO"),
                            CardNO = ReadInt(reader, "cardNO"),
                            PortNO = ReadInt(reader, "portNO"),
                            OntNO = ReadInt(reader, "ontNO"),
                        });
                    }
                }
            }

            return rows;
        }

        public async Task<int> UpdateResultAsync(int id, string operStatus, DateTime? lastChange)
        {
            const string sql = @"
                UPDATE dbo.Serial_Status_Check
                SET OperStatus = @OperStatus,
                    LastChange = @LastChange
                WHERE Id = @Id";

            using (var conn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.CommandType = CommandType.Text;
                cmd.CommandTimeout = 60;
                cmd.Parameters.Add("@Id", SqlDbType.Int).Value = id;
                cmd.Parameters.Add("@OperStatus", SqlDbType.NVarChar, 50).Value = (object)operStatus ?? DBNull.Value;
                cmd.Parameters.Add("@LastChange", SqlDbType.DateTime).Value = (object)lastChange ?? DBNull.Value;

                await conn.OpenAsync();
                return await cmd.ExecuteNonQueryAsync();
            }
        }

        private static string ReadString(SqlDataReader reader, string column)
        {
            int ordinal = reader.GetOrdinal(column);
            return reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal).ToString().Trim();
        }

        private static int? ReadInt(SqlDataReader reader, string column)
        {
            int ordinal = reader.GetOrdinal(column);
            if (reader.IsDBNull(ordinal))
                return null;
            return Convert.ToInt32(reader.GetValue(ordinal));
        }
    }
}
