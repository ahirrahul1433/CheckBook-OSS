using System.Collections.Generic;

namespace CheckBook.Application.GST.Constants
{
    public class GSTStateCodeInfo
    {
        public string Code { get; }
        public string Name { get; }
        public bool IsCurrent { get; }
        public bool IsHistorical { get; }
        public string Notes { get; }

        public GSTStateCodeInfo(string code, string name, bool isCurrent, bool isHistorical, string notes = "")
        {
            Code = code;
            Name = name;
            IsCurrent = isCurrent;
            IsHistorical = isHistorical;
            Notes = notes;
        }
    }

    public static class GSTConstants
    {
        public static readonly IReadOnlyDictionary<string, GSTStateCodeInfo> ValidStateCodes = new Dictionary<string, GSTStateCodeInfo>
        {
            { "01", new GSTStateCodeInfo("01", "Jammu and Kashmir", true, false) },
            { "02", new GSTStateCodeInfo("02", "Himachal Pradesh", true, false) },
            { "03", new GSTStateCodeInfo("03", "Punjab", true, false) },
            { "04", new GSTStateCodeInfo("04", "Chandigarh", true, false) },
            { "05", new GSTStateCodeInfo("05", "Uttarakhand", true, false) },
            { "06", new GSTStateCodeInfo("06", "Haryana", true, false) },
            { "07", new GSTStateCodeInfo("07", "Delhi", true, false) },
            { "08", new GSTStateCodeInfo("08", "Rajasthan", true, false) },
            { "09", new GSTStateCodeInfo("09", "Uttar Pradesh", true, false) },
            { "10", new GSTStateCodeInfo("10", "Bihar", true, false) },
            { "11", new GSTStateCodeInfo("11", "Sikkim", true, false) },
            { "12", new GSTStateCodeInfo("12", "Arunachal Pradesh", true, false) },
            { "13", new GSTStateCodeInfo("13", "Nagaland", true, false) },
            { "14", new GSTStateCodeInfo("14", "Manipur", true, false) },
            { "15", new GSTStateCodeInfo("15", "Mizoram", true, false) },
            { "16", new GSTStateCodeInfo("16", "Tripura", true, false) },
            { "17", new GSTStateCodeInfo("17", "Meghalaya", true, false) },
            { "18", new GSTStateCodeInfo("18", "Assam", true, false) },
            { "19", new GSTStateCodeInfo("19", "West Bengal", true, false) },
            { "20", new GSTStateCodeInfo("20", "Jharkhand", true, false) },
            { "21", new GSTStateCodeInfo("21", "Odisha", true, false) },
            { "22", new GSTStateCodeInfo("22", "Chhattisgarh", true, false) },
            { "23", new GSTStateCodeInfo("23", "Madhya Pradesh", true, false) },
            { "24", new GSTStateCodeInfo("24", "Gujarat", true, false) },
            { "25", new GSTStateCodeInfo("25", "Daman and Diu", false, true, "Historical: Merged into 26 (Dadra and Nagar Haveli and Daman and Diu)") },
            { "26", new GSTStateCodeInfo("26", "Dadra and Nagar Haveli and Daman and Diu", true, false, "Current merged UT code") },
            { "27", new GSTStateCodeInfo("27", "Maharashtra", true, false) },
            { "28", new GSTStateCodeInfo("28", "Andhra Pradesh (Old)", false, true, "Historical: Pre-split AP") },
            { "29", new GSTStateCodeInfo("29", "Karnataka", true, false) },
            { "30", new GSTStateCodeInfo("30", "Goa", true, false) },
            { "31", new GSTStateCodeInfo("31", "Lakshadweep", true, false) },
            { "32", new GSTStateCodeInfo("32", "Kerala", true, false) },
            { "33", new GSTStateCodeInfo("33", "Tamil Nadu", true, false) },
            { "34", new GSTStateCodeInfo("34", "Puducherry", true, false) },
            { "35", new GSTStateCodeInfo("35", "Andaman and Nicobar Islands", true, false) },
            { "36", new GSTStateCodeInfo("36", "Telangana", true, false) },
            { "37", new GSTStateCodeInfo("37", "Andhra Pradesh (New)", true, false, "Current AP after split") },
            { "38", new GSTStateCodeInfo("38", "Ladakh", true, false, "Separated from J&K (01)") },
            { "97", new GSTStateCodeInfo("97", "Other Territory", true, false) }
        };

        public static bool IsValidStateCode(string? code)
        {
            if (string.IsNullOrWhiteSpace(code)) return false;
            return ValidStateCodes.ContainsKey(code);
        }
    }
}

