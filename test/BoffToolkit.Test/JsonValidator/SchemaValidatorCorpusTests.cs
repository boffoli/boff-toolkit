using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BoffToolkit.Test.JsonValidator {
    /// <summary>
    /// The corpus of RedCrab's schemas and documents gives the verdicts that Boff.Toolkit 1.8.4 gave with Newtonsoft.Json.Schema.
    /// </summary>
    public class SchemaValidatorCorpusTests {
        internal static readonly string Root = Path.Combine(AppContext.BaseDirectory, "JsonValidator", "RedCrab");

        // The engine edges where 1.9.0 answers otherwise, outside what RedCrab uses, with the verdict of 1.9.0.
        private static readonly Dictionary<string, string> KnownDifferences = new(StringComparer.Ordinal) {
            // 1.8.4 read only the leading comment, and validated nothing.
            ["contract/comments"] = "invalid",
            // A negative minLength makes the schema invalid.
            ["edge/minLength negative"] = "invalid",
            // email follows JsonSchema.Net.
            ["format/email \"a@b.c\""] = "invalid",
            ["format/email \"a@b\""] = "invalid",
            ["format/email \"\\u00E0@b.it\""] = "invalid",
        };

        [Fact]
        public void Every_item_gets_the_verdict_of_1_8_4() {
            var expected = File.ReadLines(Path.Combine(Root, "verdicts-1.8.4.tsv"))
                .Where(line => !line.StartsWith("#", StringComparison.Ordinal))
                .Select(line => line.Split('\t'))
                .ToDictionary(parts => parts[0], parts => (Group: parts[1], Verdict: parts[2]), StringComparer.Ordinal);
            var items = RedCrabCorpus.Build(Root, repetitions: 1);

            var differences = new List<string>();
            var redcrab = 0;
            foreach (var item in items) {
                Assert.True(expected.TryGetValue(item.Id, out var recorded), $"no verdict of 1.8.4 for '{item.Id}'");
                var (verdict, message) = item.Run();
                var wanted = KnownDifferences.TryGetValue(item.Id, out var known) ? known : recorded.Verdict;
                if (verdict != wanted) {
                    differences.Add($"{item.Id}: 1.8.4 {recorded.Verdict}, expected {wanted}, got {verdict} ({message})");
                }
                if (item.Group == "redcrab") {
                    redcrab++;
                }
            }

            Assert.True(redcrab > 1500, $"only {redcrab} RedCrab items");
            Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
        }

        [Fact]
        public void The_known_differences_are_still_different_from_1_8_4() {
            var expected = File.ReadLines(Path.Combine(Root, "verdicts-1.8.4.tsv"))
                .Where(line => !line.StartsWith("#", StringComparison.Ordinal))
                .Select(line => line.Split('\t'))
                .ToDictionary(parts => parts[0], parts => parts[2], StringComparer.Ordinal);

            var items = RedCrabCorpus.Build(Root, repetitions: 1).ToDictionary(i => i.Id, StringComparer.Ordinal);

            foreach (var (id, verdict) in KnownDifferences) {
                Assert.NotEqual(expected[id], verdict);
                Assert.Equal("edge", items[id].Group);
            }
        }
    }
}
