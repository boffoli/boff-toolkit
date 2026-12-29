namespace BoffToolkit.Scheduling.Internal.PeriodRules {
    /// <summary>
    /// A calendar rule that knows its first occurrence at or after a moment, the moment itself included: the first run of
    /// a scheduler with that rule (BRS-BTK-POST-2).
    /// </summary>
    internal interface IFirstOccurrence {
        /// <summary>
        /// The rule's first occurrence at or after <paramref name="fromTime"/>: <paramref name="fromTime"/> itself when it is
        /// an occurrence, otherwise the first day (or time of day) of the rule after it, one day, week, month or year later
        /// and never a whole interval later: the interval counts from the first run.
        /// </summary>
        /// <param name="fromTime">The moment from which the occurrence is searched, included.</param>
        /// <returns>The first occurrence at or after <paramref name="fromTime"/>.</returns>
        DateTime GetFirstOccurrence(DateTime fromTime);
    }
}
