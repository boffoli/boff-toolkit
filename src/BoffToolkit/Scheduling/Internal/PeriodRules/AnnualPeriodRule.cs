using BoffToolkit.Scheduling.PeriodRules;

namespace BoffToolkit.Scheduling.Internal.PeriodRules {
    /// <summary>
    /// Implements an annual period rule with the option to specify an interval in years.
    /// </summary>
    /// <remarks>
    /// Represents an event that occurs every specified number of years on a given month and day. A rule on 29 February runs on
    /// 28 February in a year without it (BRS-BTK-POST-9); a day its month never has (30 February, 31 April) is refused.
    /// </remarks>
    /// <remarks>
    /// Creates a new instance of <see cref="AnnualPeriodRule"/> for an annual event with a custom interval.
    /// </remarks>
    /// <param name="month">The month of the year (1-12).</param>
    /// <param name="day">The day of the month (1-31), one that the month has at least in a leap year.</param>
    /// <param name="yearsInterval">The interval in years between occurrences. Default is 1 year.</param>
    internal class AnnualPeriodRule(int month, int day, int yearsInterval = AnnualPeriodRule.DefaultInterval) : IAnnualPeriodRule, IFirstOccurrence {
        private const int DefaultInterval = 1; // Default interval of 1 year
        private const int LeapYear = 2000;     // a leap year: the days a month has at most

        private readonly int _month = (month >= 1 && month <= 12)
                ? month
                : throw new ArgumentException("The month must be a value between 1 and 12.", nameof(month));
        private readonly int _day = (day >= 1 && day <= 31)
                ? (month < 1 || month > 12 || day <= DateTime.DaysInMonth(LeapYear, month)
                    ? day
                    : throw new ArgumentException($"The month {month} never has a day {day}.", nameof(day)))
                : throw new ArgumentException("The day must be a value between 1 and 31.", nameof(day));
        private readonly int _yearsInterval = yearsInterval > 0
                ? yearsInterval
                : throw new ArgumentException("The years interval must be greater than zero.", nameof(yearsInterval));

        /// <inheritdoc />
        public DateTime GetNextOccurrence(DateTime fromTime) => Occurrence(fromTime, inclusive: false);

        /// <inheritdoc />
        public DateTime GetFirstOccurrence(DateTime fromTime) => Occurrence(fromTime, inclusive: true);

        /// <summary>
        /// The day in the year of <paramref name="fromTime"/>, at midnight, or in the year the interval later when that has
        /// passed (the next year for the first occurrence, BRS-BTK-POST-2) (or is <paramref name="fromTime"/> itself and <paramref name="inclusive"/> is <c>false</c>).
        /// </summary>
        private DateTime Occurrence(DateTime fromTime, bool inclusive) {
            var nextDate = InYear(fromTime.Year, fromTime.Kind);
            if (nextDate < fromTime || (!inclusive && nextDate == fromTime)) {
                nextDate = InYear(fromTime.Year + (inclusive ? 1 : _yearsInterval), fromTime.Kind);
            }

            return nextDate;
        }

        /// <summary>
        /// The rule's day in <paramref name="year"/>, at midnight: the last day of the month when the year lacks the day
        /// (29 February in a common year).
        /// </summary>
        private DateTime InYear(int year, DateTimeKind kind) =>
            new(year, _month, Math.Min(_day, DateTime.DaysInMonth(year, _month)), 0, 0, 0, kind);

        /// <inheritdoc />
        public int Month => _month;

        /// <inheritdoc />
        public int Day => _day;

        /// <inheritdoc />
        public int YearsInterval => _yearsInterval;
    }
}