using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using NLog;

namespace Serial_Status_Check
{
    class Program
    {
        private static readonly Logger log = LogManager.GetCurrentClassLogger();
        private const string GENERAL_HASHING_PASSWORD = "7eMb3L";

        static async Task Main(string[] args)
        {
            var config = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
                .Build();

            log.Debug("****************************************************************************************************");
            log.Debug("Serial_Status_Check started");

            int total = 0, updated = 0, failed = 0, skipped = 0;

            try
            {
                string encryptedConnectionString = config.GetConnectionString("SerialStatusDb");
                string connectionString = string.IsNullOrWhiteSpace(encryptedConnectionString)
                    ? encryptedConnectionString
                    : UnlimitedEncryption.UnlimitedCipher.DecryptString(encryptedConnectionString, GENERAL_HASHING_PASSWORD);
                var repository = new SerialStatusRepository(connectionString);
                var vendorClient = new VendorApiClient(
                    config.GetSection("AppSettings:VendorActionsApi_Url").Value,
                    config.GetValue<int>("AppSettings:VendorRequestTimeoutSeconds"));
                int delayEveryRows = config.GetValue<int>("AppSettings:DelayEveryRows");
                if (delayEveryRows <= 0)
                    delayEveryRows = 2;
                int delayMinutes = config.GetValue<int>("AppSettings:DelayMinutes");
                if (delayMinutes <= 0)
                    delayMinutes = 1;

                List<SerialStatusRow> rows = await repository.GetRowsAsync();
                log.Info($"Rows loaded from dbo.Serial_Status_Check: {rows.Count}");

                foreach (SerialStatusRow row in rows)
                {
                    total++;

                    try
                    {
                        if (!TryResolveOltType(row, out string canonicalOltType, out string skipReason))
                        {
                            skipped++;
                            log.Warn($"Skip Serial={row.SerialNumber}: {skipReason}");
                            continue;
                        }

                        log.Info($"Serial={row.SerialNumber}, OltType={canonicalOltType} - calling OpticalMeasurements");

                        var (result, requestJson, responseJson) = await vendorClient.CallAsync(row, canonicalOltType);
                        log.Debug($"Serial={row.SerialNumber} request: {requestJson}");
                        log.Debug($"Serial={row.SerialNumber} response: {responseJson}");

                        if (!result.Success)
                        {
                            failed++;
                            log.Error($"Serial={row.SerialNumber} vendor failed: ErrorCode={result.ErrorCode}, Desc={result.ErrorDesc}");
                            continue;
                        }

                        if (string.IsNullOrWhiteSpace(result.OperStatus) || !result.LastChange.HasValue)
                        {
                            failed++;
                            log.Warn($"Serial={row.SerialNumber} incomplete — not updating (OperStatus={result.OperStatus ?? "(null)"}, LastChange={result.LastChange}). Raw response: {responseJson}");
                            continue;
                        }

                        int affected = await repository.UpdateResultAsync(row.Id, result.OperStatus, result.LastChange);
                        if (affected == 0)
                        {
                            failed++;
                            log.Error($"Serial={row.SerialNumber} Id={row.Id} UPDATE affected 0 rows — check table/schema/database");
                            continue;
                        }

                        updated++;
                        log.Info($"Serial={row.SerialNumber} Id={row.Id} updated (rows affected={affected}): OperStatus={result.OperStatus}, LastChange={result.LastChange}");
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        log.Error(ex, $"Serial={row.SerialNumber} failed");
                    }

                    if (delayEveryRows > 0
                        && total % delayEveryRows == 0
                        && total < rows.Count)
                    {
                        log.Info($"Processed {total} rows — pausing {delayMinutes} minute(s) before next batch");
                        await Task.Delay(TimeSpan.FromMinutes(delayMinutes));
                    }
                }
            }
            catch (Exception e)
            {
                log.Error(e, "Serial_Status_Check fatal error");
            }

            log.Info($"Serial_Status_Check summary: total={total}, updated={updated}, failed={failed}, skipped={skipped}");
            log.Debug("Serial_Status_Check ended");
            LogManager.Shutdown();
        }

        private static bool TryResolveOltType(SerialStatusRow row, out string canonicalOltType, out string skipReason)
        {
            canonicalOltType = null;
            skipReason = null;

            if (string.IsNullOrWhiteSpace(row.SerialNumber))
            {
                skipReason = "SerialNumber is empty";
                return false;
            }

            if (string.Equals(row.OltType, "Nokia", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(row.OltName)
                    || !row.ShelfNO.HasValue
                    || !row.CardNO.HasValue
                    || !row.PortNO.HasValue
                    || !row.OntNO.HasValue)
                {
                    skipReason = $"Nokia row is missing required fields: oltName={row.OltName}, shelfNO={row.ShelfNO}, cardNO={row.CardNO}, portNO={row.PortNO}, ontNO={row.OntNO}";
                    return false;
                }

                canonicalOltType = "Nokia";
                return true;
            }

            if (string.Equals(row.OltType, "Dasan", StringComparison.OrdinalIgnoreCase))
            {
                canonicalOltType = "Dasan";
                return true;
            }

            skipReason = $"Unsupported OltType '{row.OltType}' (expected Nokia/Dasan)";
            return false;
        }
    }
}
