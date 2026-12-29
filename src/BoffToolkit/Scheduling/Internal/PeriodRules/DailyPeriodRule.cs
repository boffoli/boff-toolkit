using System;
using BoffToolkit.Scheduling.PeriodRules;

namespace BoffToolkit.Scheduling.Internal.PeriodRules {
    /// <summary>
    /// Implements a daily period rule with the option to specify an interval in days.
    /// </summary>
    /// <remarks>
    /// Represents an event that occurs every specified number of days at a given time of day.
    /// </remarks>
    /// <remarks>
    /// Creates a new instance of <see cref="DailyPeriodRule"/> for an event that occurs every n days.
    /// </remarks>
    /// <param name="timeOfDay">The time of day for the event as a <see cref="DateTime"/>.</param>
    /// <param name="daysInterval">The interval in days between occurrences. Default is 1 day.</param>
    internal class DailyPeriodRule(DateTime timeOfDay, int daysInterval = DailyPeriodRule.DefaultInterval) : IDailyPeriodRule, IFirstOccurrence {
        private const int DefaultInterval = 1;

        private readonly TimeSpan _timeOfDay = (timeOfDay.TimeOfDay >= TimeSpan.Zero && timeOfDay.TimeOfDay < TimeSpan.FromDays(1))
                ? timeOfDay.TimeOfDay
                : throw new ArgumentException("The time of day must be between 00:00 and 23:59.", nameof(timeOfDay));
        private readonly int _daysInterval = daysInterval > 0
                ? daysInterval
                : throw new ArgumentException("The daily interval must be greater than zero.", nameof(daysInterval));

        /// <inheritdoc />
        public DateTime GetNextOccurrence(DateTime fromTime) => Occurrence(fromTime, inclusive: false);

        /// <inheritdoc />
        public DateTime GetFirstOccurrence(DateTime fromTime) => Occurrence(fromTime, inclusive: true);

        /// <summary>
        /// The time of day on the day of <paramref name="fromTime"/>, or the interval later when that has passed (one day later for the first occurrence, BRS-BTK-POST-2) (or is
        /// <paramref name="fromTime"/> itself and <paramref name="inclusive"/> is <c>false</c>).
        /// </summary>
        private DateTime Occurrence(DateTime fromTime, bool inclusive) {
            var nextDate = fromTime.Date.Add(_timeOfDay);
            if (nextDate < fromTime || (!inclusive && nextDate == fromTime)) {
                nextDate = nextDate.AddDays(inclusive ? 1 : _daysInterval);
            }

            return nextDate;
        }

        /// <inheritdoc />
        public TimeSpan TimeOfDay => _timeOfDay;

        /// <inheritdoc />
        public int DaysInterval => _daysInterval;
    }
}