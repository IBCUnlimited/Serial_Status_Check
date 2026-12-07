using System;

namespace Serial_Status_Check
{
    public class SerialStatusRow
    {
        public int Id { get; set; }
        public string OltType { get; set; }
        public string SerialNumber { get; set; }
        public string OltName { get; set; }
        public int? ShelfNO { get; set; }
        public int? CardNO { get; set; }
        public int? PortNO { get; set; }
        public int? OntNO { get; set; }
    }

    public class OpticalResult
    {
        public bool Success { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorDesc { get; set; }
        public string OperStatus { get; set; }
        public DateTime? LastChange { get; set; }
    }
}
