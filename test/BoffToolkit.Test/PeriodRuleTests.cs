using System;
using BoffToolkit.Scheduling.Factories;

namespace BoffToolkit.Test {
    /// <summary>
    /// The calendar rules on the days that some months or years lack (BRS-BTK-POST-9).
    /// </summary>
    public class PeriodRuleTests {
        /// <summary>
        /// BRS-BTK-POST-9: an annual rule on 29 February runs on 28 February in a year without it, on 29 February in a leap
        /// year, and never throws. Before the fix the rule built 29 February of a common year, and threw.
        /// </summary>
        [Fact]
        public void An_annual_rule_on_29_February_runs_on_28_February_in_a_common_year() {
            var rule = PeriodRuleFactory.CreateAnnualPeriodRule(2, 29);

            Assert.Equal(new DateTime(2027, 2, 28), rule.GetNextOccurrence(new DateTime(2027, 1, 10)));
            Assert.Equal(new DateTime(2028, 2, 29), rule.GetNextOccurrence(new DateTime(2027, 3, 1)));
            Assert.Equal(new DateTime(2028, 2, 29), rule.GetNextOccurrence(new DateTime(2027, 2, 28)));
            Assert.Equal(new DateTime(2029, 2, 28), rule.GetNextOccurrence(new DateTime(2028, 2, 29)));
        }

        /// <summary>
        /// BRS-BTK-POST-9: an annual rule on 29 February every four years, from a common year, stays on the last day of
        /// February.
        /// </summary>
        [Fact]
        public void An_annual_rule_on_29_February_with_an_interval_never_throws() {
            var rule = PeriodRuleFactory.CreateAnnualPeriodRule(2, 29, 4);

            Assert.Equal(new DateTime(2031, 2, 28), rule.GetNextOccurrence(new DateTime(2027, 6, 1)));
            Assert.Equal(new DateTime(2032, 2, 29), rule.GetNextOccurrence(new DateTime(2028, 3, 1)));
        }

        /// <summary>
        /// BRS-BTK-POST-9: a day that its month never has (30 February, 31 April) is refused when the rule is made, not when
        /// it first runs.
        /// </summary>
        [Fact]
        public void An_annual_rule_on_a_day_its_month_never_has_is_refused() {
            Assert.Throws<ArgumentException>(() => PeriodRuleFactory.CreateAnnualPeriodRule(2, 30));
            Assert.Throws<ArgumentException>(() => PeriodRuleFactory.CreateAnnualPeriodRule(4, 31));
        }
    }
}
