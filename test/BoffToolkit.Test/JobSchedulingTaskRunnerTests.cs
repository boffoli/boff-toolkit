using System;
using System.Threading;
using System.Threading.Tasks;
using BoffToolkit.Scheduling.Factories;
using BoffToolkit.Scheduling.Internal.Callbacks;
using BoffToolkit.Scheduling.Internal.Contexts;
using BoffToolkit.Scheduling.Internal.TaskManagers;

namespace BoffToolkit.Test {
    /// <summary>
    /// The scheduling loop's own computations and checks, reached through its internal seams: the first run of each rule
    /// (BRS-BTK-POST-2), the next run against the end time (BRS-BTK-POST-3), and no callback after a stop that came while
    /// the wait ended (BRS-BTK-POST-7). No case waits for a rule's real time.
    /// </summary>
    public class JobSchedulingTaskRunnerTests {
        private static readonly TimeSpan Generous = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

        private static readonly DateTime Morning = new(2026, 12, 29, 9, 0, 0); // a Tuesday

        /// <summary>
        /// BRS-BTK-POST-2: a period rule's first run is its start time, or now when the start time has passed.
        /// </summary>
        [Fact]
        public void The_first_run_of_a_period_is_the_start_time_or_now() {
            var rule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Hour);

            Assert.Equal(Morning.AddMinutes(30), JobSchedulingTaskRunner.FirstRun(rule, Morning.AddMinutes(30), Morning));
            Assert.Equal(Morning, JobSchedulingTaskRunner.FirstRun(rule, Morning.AddDays(-1), Morning));
        }

        /// <summary>
        /// BRS-BTK-POST-2: a daily rule's first run is its first occurrence at or after the later of the start time and now:
        /// later today when its time of day has not come, tomorrow when it has, now when now is its time of day, and from the
        /// start time when that is ahead. Before the fix the first run was the later of the start time and now.
        /// </summary>
        [Fact]
        public void The_first_run_of_a_daily_rule_is_its_first_occurrence_at_or_after_the_start() {
            var rule = PeriodRuleFactory.CreateDailyPeriodRule(new DateTime(2000, 1, 1, 10, 0, 0));

            Assert.Equal(Morning.Date.AddHours(10), JobSchedulingTaskRunner.FirstRun(rule, Morning.AddHours(-1), Morning));
            Assert.Equal(Morning.Date.AddDays(1).AddHours(10), JobSchedulingTaskRunner.FirstRun(rule, Morning.AddHours(-1), Morning.AddHours(2)));
            Assert.Equal(Morning.Date.AddHours(10), JobSchedulingTaskRunner.FirstRun(rule, Morning.AddHours(-1), Morning.Date.AddHours(10)));
            Assert.Equal(Morning.Date.AddDays(2).AddHours(10), JobSchedulingTaskRunner.FirstRun(rule, Morning.Date.AddDays(2).AddHours(7), Morning));
        }

        /// <summary>
        /// BRS-BTK-POST-2: a start time exactly on an occurrence is the first run, also for a rule with an interval and at
        /// midnight, where the rule's next occurrence from a tick before would skip a whole interval.
        /// </summary>
        [Fact]
        public void A_start_time_on_an_occurrence_is_the_first_run_also_with_an_interval() {
            var midnight = new DateTime(2027, 1, 1);

            Assert.Equal(midnight, JobSchedulingTaskRunner.FirstRun(PeriodRuleFactory.CreateDailyPeriodRule(midnight, 2), midnight, Morning));
            Assert.Equal(midnight, JobSchedulingTaskRunner.FirstRun(PeriodRuleFactory.CreateMonthlyPeriodRule(1, 2), midnight, Morning));
            Assert.Equal(midnight, JobSchedulingTaskRunner.FirstRun(PeriodRuleFactory.CreateAnnualPeriodRule(1, 1, 3), midnight, Morning));
            Assert.Equal(midnight, JobSchedulingTaskRunner.FirstRun(PeriodRuleFactory.CreateWeeklyPeriodRule(DayOfWeek.Friday, 2), midnight, Morning));
        }

        /// <summary>
        /// BRS-BTK-POST-2: when the rule's occurrence of this day, week, month or year has passed, the first run is the next
        /// one a day, a week, a month or a year later, never a whole interval later: the interval counts from the first run.
        /// </summary>
        [Fact]
        public void The_first_occurrence_after_a_passed_one_is_one_unit_later_not_a_whole_interval() {
            // Morning is Tuesday 29 December 2026 at 9; each rule's occurrence of this day, week, month or year has passed.
            Assert.Equal(Morning.Date.AddDays(1).AddHours(8),
                JobSchedulingTaskRunner.FirstRun(PeriodRuleFactory.CreateDailyPeriodRule(new DateTime(2000, 1, 1, 8, 0, 0), 3), Morning, Morning));
            Assert.Equal(new DateTime(2027, 1, 4),
                JobSchedulingTaskRunner.FirstRun(PeriodRuleFactory.CreateWeeklyPeriodRule(DayOfWeek.Monday, 2), Morning.Date.AddDays(-1).AddHours(1), Morning));
            Assert.Equal(new DateTime(2027, 1, 5),
                JobSchedulingTaskRunner.FirstRun(PeriodRuleFactory.CreateMonthlyPeriodRule(5, 3), Morning, Morning));
            Assert.Equal(new DateTime(2027, 3, 1),
                JobSchedulingTaskRunner.FirstRun(PeriodRuleFactory.CreateAnnualPeriodRule(3, 1, 4), Morning, Morning));
        }

        /// <summary>
        /// BRS-BTK-POST-2: the weekly, monthly and annual rules' first runs are their first occurrences at or after the start.
        /// </summary>
        [Fact]
        public void The_first_run_of_a_weekly_monthly_or_annual_rule_is_its_first_occurrence() {
            Assert.Equal(new DateTime(2027, 1, 1), JobSchedulingTaskRunner.FirstRun(PeriodRuleFactory.CreateWeeklyPeriodRule(DayOfWeek.Friday), Morning.AddDays(-7), Morning));
            Assert.Equal(new DateTime(2027, 1, 15), JobSchedulingTaskRunner.FirstRun(PeriodRuleFactory.CreateMonthlyPeriodRule(15), Morning.AddDays(-7), Morning));
            Assert.Equal(new DateTime(2027, 2, 28), JobSchedulingTaskRunner.FirstRun(PeriodRuleFactory.CreateAnnualPeriodRule(2, 29), Morning.AddDays(-7), Morning));
        }

        /// <summary>
        /// BRS-BTK-POST-3: the next run is counted from the run's scheduled moment, so a run due at the end time is the next
        /// run even when the loop woke late; occurrences the loop missed make one run, the latest that has come, never past
        /// the end time.
        /// </summary>
        [Fact]
        public void The_next_run_is_counted_from_the_scheduled_moment_and_stops_at_the_end_time() {
            var rule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Hour);
            var end = Morning + Hour;

            Assert.Equal(end, JobSchedulingTaskRunner.NextRun(rule, Morning, Morning.AddMilliseconds(5), end));
            Assert.Equal(end, JobSchedulingTaskRunner.NextRun(rule, Morning, end.AddMilliseconds(5), end));
            Assert.Equal(Morning + Hour + Hour, JobSchedulingTaskRunner.NextRun(rule, Morning, Morning.AddHours(2.5), null));
            Assert.Equal(end, JobSchedulingTaskRunner.NextRun(rule, Morning, Morning.AddHours(5), end));
        }

        /// <summary>
        /// BRS-BTK-POST-7: a wait that ends after a stop was asked starts no callback. The context's wait is replaced by one
        /// that waits for real but ignores the token, and asks the stop as it ends: the loop then reaches the start of the
        /// callback with its token canceled, which a real wait on a canceled token can only do in the instant between the
        /// end of the wait and the start of the callback. The case proves the check before the start is there; it cannot
        /// prove anything about a stop asked after that check, which may still see the callback start.
        /// </summary>
        [Fact]
        public async Task A_wait_that_ends_after_a_stop_starts_no_callback() {
            var ran = 0;
            var adapter = CallbackAdapter<object, object>.Create(() => { Interlocked.Increment(ref ran); });
            var context = new JobSchedulerContext(DateTime.Now.AddMilliseconds(50), PeriodRuleFactory.CreateTimeSpanPeriodRule(Hour), adapter);
            JobSchedulerTaskManager? manager = null;
            var waits = 0;
            context.Delay = async (span, _) => {
                await Task.Delay(span);
                if (Interlocked.Increment(ref waits) == 1) {
                    manager!.Stop();
                }
            };
            manager = new JobSchedulerTaskManager(context);

            manager.Start();
            await manager.Run.WaitAsync(Generous);

            Assert.Null(context.LastRun);
            Assert.Equal(0, Volatile.Read(ref ran));
        }
    }
}
