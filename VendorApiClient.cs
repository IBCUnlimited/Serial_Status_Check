using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Serial_Status_Check
{
    public class VendorApiClient
    {
        private const string SuccessCode = "00";
        private const string ApiCode = "0314";

        private readonly string _url;
        private readonly int _timeoutSeconds;
        private readonly HttpClient _httpClient;

        public VendorApiClient(string baseUrl, int timeoutSeconds)
        {
            if (string.IsNullOrWhiteSpace(baseUrl))
                throw new InvalidOperationException("AppSettings:VendorActionsApi_Url is missing from configuration");

            _url = baseUrl.TrimEnd('/') + "/Vendor/OpticalMeasurements";
            _timeoutSeconds = timeoutSeconds > 0 ? timeoutSeconds : 60;

            var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true
            };
            _httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(_timeoutSeconds)
            };
        }

        public JObject BuildRequest(SerialStatusRow row, string canonicalOltType)
        {
            var body = new JObject
            {
                ["SerialNumber"] = row.SerialNumber,
                ["oltType"] = canonicalOltType,
            };

            if (!string.IsNullOrWhiteSpace(row.OltName))
                body["oltName"] = row.OltName;

            if (string.Equals(canonicalOltType, "Nokia", StringComparison.OrdinalIgnoreCase))
            {
                body["rackNO"] = 1;
                body["shelfNO"] = row.ShelfNO;
                body["cardNO"] = row.CardNO;
                body["portNO"] = row.PortNO;
                body["ontNO"] = row.OntNO;
            }

            return new JObject
            {
                ["Header"] = new JObject
                {
                    ["ProcessId"] = Guid.NewGuid().ToString(),
                    ["ActivityId"] = Guid.NewGuid().ToString(),
                    ["ApiCode"] = ApiCode,
                    ["From"] = "SerialStatusCheck",
                    ["To"] = "VendorApi",
                },
                ["Body"] = body,
            };
        }

        public async Task<(OpticalResult Result, string RequestJson, string ResponseJson)> CallAsync(SerialStatusRow row, string canonicalOltType)
        {
            JObject request = BuildRequest(row, canonicalOltType);
            string requestJson = request.ToString(Formatting.None);
            string responseJson = null;

            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(_timeoutSeconds)))
                using (var content = new StringContent(requestJson, Encoding.UTF8, "application/json"))
                {
                    HttpResponseMessage response = await _httpClient.PostAsync(_url, content, cts.Token);
                    responseJson = await response.Content.ReadAsStringAsync();
                }
            }
            catch (OperationCanceledException)
            {
                return (Fail("TIMEOUT", $"Vendor API timeout after {_timeoutSeconds} seconds"), requestJson, responseJson);
            }
            catch (Exception ex)
            {
                return (Fail("HTTP", ex.Message), requestJson, responseJson);
            }

            return (ParseResponse(responseJson, canonicalOltType), requestJson, responseJson);
        }

        private static OpticalResult ParseResponse(string responseJson, string oltType)
        {
            if (string.IsNullOrWhiteSpace(responseJson))
                return Fail("EMPTY", "Empty response from Vendor API");

            JObject root;
            try
            {
                root = JObject.Parse(responseJson);
            }
            catch (Exception)
            {
                return Fail("PARSE", "Vendor API response is not valid JSON");
            }

            JToken header = Child(root, "Header");
            string errorCode = Child(header, "ErrorCode")?.ToString();
            string errorDesc = Child(header, "ErrorCodeDesc")?.ToString();

            if (!string.Equals(errorCode, SuccessCode, StringComparison.OrdinalIgnoreCase))
                return Fail(errorCode ?? "NO_CODE", errorDesc ?? "Vendor API returned an error");

            JToken dResult = Child(Child(root, "Body"), "dResult");
            if (dResult == null || dResult.Type == JTokenType.Null)
                return Fail("NO_DRESULT", "dResult missing in Vendor API response");

            JToken operStatus = Child(dResult, "OperStatus");
            JToken lastChangeMinutes = Child(dResult, "LastChangeTimeMinutes");

            return new OpticalResult
            {
                Success = true,
                ErrorCode = errorCode,
                ErrorDesc = errorDesc,
                OperStatus = MapOperStatusToUpDown(oltType, operStatus),
                LastChange = MapLastChange(lastChangeMinutes?.ToString()),
            };
        }

        private static string MapOperStatusToUpDown(string oltType, JToken operStatusToken)
        {
            string raw = operStatusToken?.Type == JTokenType.Integer || operStatusToken?.Type == JTokenType.Float
                ? operStatusToken.ToString()
                : operStatusToken?.ToString()?.Trim();

            if (string.IsNullOrWhiteSpace(raw))
                return null;

            string v = raw.Trim();

            if (string.Equals(oltType, "Dasan", StringComparison.OrdinalIgnoreCase))
            {
                if (v == "1" || string.Equals(v, "up", StringComparison.OrdinalIgnoreCase))
                    return "UP";
                if (v == "2" || v == "0" || string.Equals(v, "down", StringComparison.OrdinalIgnoreCase))
                    return "DOWN";
                return null;
            }

            if (string.Equals(oltType, "Nokia", StringComparison.OrdinalIgnoreCase))
            {
                if (v == "1" || string.Equals(v, "up", StringComparison.OrdinalIgnoreCase))
                    return "UP";
                if (v == "0" || string.Equals(v, "down", StringComparison.OrdinalIgnoreCase))
                    return "DOWN";
                return null;
            }

            return null;
        }

        private static DateTime? MapLastChange(string lastChangeMinutes)
        {
            if (string.IsNullOrWhiteSpace(lastChangeMinutes))
                return DateTime.Now;

            if (!double.TryParse(lastChangeMinutes.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double minutes))
                return DateTime.Now;

            if (minutes < 0)
                minutes = 0;

            return DateTime.Now.AddMinutes(-minutes);
        }

        private static JToken Child(JToken parent, string name)
        {
            if (parent is JObject obj)
                return obj.GetValue(name, StringComparison.OrdinalIgnoreCase);
            return null;
        }

        private static OpticalResult Fail(string code, string desc)
        {
            return new OpticalResult { Success = false, ErrorCode = code, ErrorDesc = desc };
        }
    }
}
