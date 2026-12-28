using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PaviseApp
{
    internal sealed class MemoryModuleRating
    {
        private const int SodimmFormFactor = 12;

        private static readonly Regex[] patterns =
        {
            new Regex(@"^F(?<gen>[45])-(?<speed>\d{4,5})[CJ]\d", RegexOptions.CultureInvariant),
            new Regex(@"^CM[A-Z]{1,2}\d{1,3}GX(?<gen>[45])M\d[A-Z](?<speed>\d{4,5})C\d", RegexOptions.CultureInvariant),
            new Regex(@"^KF(?<gen>[45])(?<speed>\d{2})C\d", RegexOptions.CultureInvariant),
            new Regex(@"^HX(?<gen>4)(?<speed>\d{2})C\d", RegexOptions.CultureInvariant),
            new Regex(@"^BL\d{1,2}G(?<speed>\d{2})C\d{2}U(?<gen>4)", RegexOptions.CultureInvariant),
            new Regex(@"^CP\d{1,2}G(?<speed>\d{2})C\d{2}U(?<gen>5)", RegexOptions.CultureInvariant),
            new Regex(@"^(?:TEAMGROUP-)?U[DE](?<gen>[45])-(?<speed>\d{4})(?!\d)", RegexOptions.CultureInvariant),
            new Regex(@"^AX(?<gen>[45])U(?<speed>\d{4})", RegexOptions.CultureInvariant)
        };

        private int modules;
        private int recognized;
        private int slowest;

        internal int Rated
        {
            get { return modules > 0 && recognized == modules ? slowest : 0; }
        }

        internal void Add(string partNumber, int formFactor)
        {
            modules++;
            int speed = formFactor == SodimmFormFactor ? 0 : FromPartNumber(partNumber);
            if (speed == 0) return;
            recognized++;
            if (slowest == 0 || speed < slowest) slowest = speed;
        }

        internal static int FromPartNumber(string partNumber)
        {
            if (string.IsNullOrEmpty(partNumber)) return 0;
            string text = partNumber.Trim().ToUpperInvariant();
            foreach (Regex pattern in patterns)
            {
                Match match = pattern.Match(text);
                if (!match.Success) continue;
                int speed = int.Parse(match.Groups["speed"].Value, CultureInfo.InvariantCulture);
                if (speed < 100) speed = ShortSpeed(speed);
                bool ddr5 = match.Groups["gen"].Value == "5";
                return ddr5 ? (speed >= 4800 && speed <= 10000 ? speed : 0) : (speed >= 2133 && speed <= 5333 ? speed : 0);
            }
            return 0;
        }

        private static bool HalfRateReading(int configured, int partRated)
        {
            if (partRated <= 0 || Math.Abs(configured * 2 - partRated) * 100 > partRated * 5) return false;
            foreach (int standard in new[] { 2133, 2400, 2666 }) if (Math.Abs(configured - standard) <= 7) return false;
            return true;
        }

        internal static bool BelowRated(int configured, int partRated, int reportedRated)
        {
            if (configured <= 0) return false;
            if (HalfRateReading(configured, partRated)) configured *= 2;
            return partRated > 0 ? configured * 100 < partRated * 95 : reportedRated > 0 && configured * 10 < reportedRated * 9;
        }

        private static int ShortSpeed(int code)
        {
            switch (code)
            {
                case 21: return 2133;
                case 26: return 2666;
                case 29: return 2933;
                case 37: return 3733;
                case 41: return 4133;
                case 42: return 4266;
                case 46: return 4600;
                case 53: return 5333;
                default: return code * 100;
            }
        }
    }
}
