using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using BoffToolkit.JsonValidator;
using Json.Schema;

namespace BoffToolkit.Test.JsonValidator {
    /// <summary>
    /// The validator on JsonSchema.Net: no quota, the settings that keep RedCrab's verdicts, the shape of its answers.
    /// </summary>
    public class SchemaValidatorTests {
        private static readonly string ContractSchema = File.ReadAllText(Path.Combine(SchemaValidatorCorpusTests.Root,
            "src", "Boundary", "RedCrab.OperationContract", "Json", "Schemas", "settings.cluster.schema.json"));

        private static readonly string Contract = File.ReadAllText(Path.Combine(SchemaValidatorCorpusTests.Root,
            "src", "Boundary", "RedCrab.OperationContract", "Json", "Examples", "settings.cluster.json"));

        // Newtonsoft.Json.Schema allowed 1000 validations an hour in a process, then refused every document.
        [Fact]
        public void Ten_thousand_validations_in_one_process_all_pass() {
            var name = JsonDocument.Parse(Contract).RootElement.GetProperty("ClusterName").GetString()!;
            var valid = 0;
            for (var i = 0; i < 10_000; i++) {
                var document = Contract.Replace($"\"{name}\"", $"\"{name}-{i}\"", StringComparison.Ordinal);
                if (SchemaValidator.TryValidate(document, ContractSchema).IsValid) {
                    valid++;
                }
            }

            Assert.Equal(10_000, valid);
            Assert.False(SchemaValidator.TryValidate(Contract.Replace($"\"{name}\"", "\"bad name\"", StringComparison.Ordinal), ContractSchema).IsValid);
        }

        [Fact]
        public void Ten_thousand_type_checks_in_one_process_all_pass() {
            for (var i = 0; i < 10_000; i++) {
                SchemaValidator.Validate(i % 2 == 0 ? typeof(string) : typeof(DateTime), "{\"type\":\"string\"}");
            }
        }

        [Theory]
        [InlineData("https://json-schema.org/draft-07/schema#")]
        [InlineData("https://json-schema.org/draft-07/schema")]
        [InlineData("http://json-schema.org/draft-07/schema#")]
        [InlineData("http://json-schema.org/draft-07/schema")]
        [InlineData("http://json-schema.org/draft-04/schema#")]
        [InlineData("https://example.com/a-meta-schema-of-ones-own")]
        public void A_declared_meta_schema_is_accepted(string id) {
            var schema = $"{{\"$schema\":\"{id}\",\"type\":\"object\",\"required\":[\"a\"]}}";

            Assert.True(SchemaValidator.TryValidate("{\"a\":1}", schema).IsValid);
            Assert.False(SchemaValidator.TryValidate("{}", schema).IsValid);
        }

        [Theory]
        [InlineData("2026-12-23T10:00:00Z", true)]
        [InlineData("2026-12-23T10:00:00", true)]
        [InlineData("2026-12-23t10:00:00z", true)]
        [InlineData("2026-12-23T10:00:00.1234567+01:00", true)]
        [InlineData("2026-12-23T10:00:00+0100", true)]
        [InlineData("2024-02-29T00:00:00Z", true)]
        [InlineData("2026-02-29T00:00:00Z", false)]
        [InlineData("2026-12-23 10:00:00Z", false)]
        [InlineData("2026-12-23T10:00Z", false)]
        [InlineData("2026-12-23", false)]
        [InlineData("nope", false)]
        public void A_date_time_is_read_as_Newtonsoft_Json_Schema_read_it(string value, bool valid) {
            var result = SchemaValidator.TryValidate(JsonSerializer.Serialize(value), "{\"type\":\"string\",\"format\":\"date-time\"}");

            Assert.Equal(valid, result.IsValid);
        }

        [Fact]
        public void The_global_registries_of_JsonSchema_Net_are_not_touched() {
            SchemaValidator.TryValidate("\"2026-12-23T10:00:00\"", "{\"type\":\"string\",\"format\":\"date-time\"}");

            var strict = JsonSchema.FromText("{\"type\":\"string\",\"format\":\"date-time\"}", new BuildOptions { Dialect = Dialect.Draft07 })
                .Evaluate(JsonDocument.Parse("\"2026-12-23T10:00:00\"").RootElement, new EvaluationOptions { RequireFormatValidation = true });
            Assert.False(strict.IsValid);
            Assert.Throws<JsonSchemaException>(() =>
                JsonSchema.FromText("{\"$schema\":\"https://json-schema.org/draft-07/schema#\",\"type\":\"string\"}"));
        }

        [Fact]
        public void A_failed_validation_names_the_place_and_the_keyword() {
            var result = SchemaValidator.TryValidate("{\"Totale\":1}",
                "{\"type\":\"object\",\"properties\":{\"Totale\":{\"type\":\"string\"}},\"required\":[\"Totale\"]}");

            Assert.False(result.IsValid);
            Assert.Contains(result.ErrorMessages, m => m.StartsWith("#/Totale: type: ", StringComparison.Ordinal));
        }

        [Fact]
        public void Validate_throws_the_same_exception_as_before() {
            var ex = Assert.Throws<Newtonsoft.Json.JsonException>(() => SchemaValidator.Validate(typeof(int), "{\"type\":\"string\"}"));

            Assert.StartsWith("Validazione fallita. Errori: ", ex.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void Text_that_is_not_JSON_and_a_schema_that_is_not_a_schema_are_refused_with_a_message() {
            var notJson = SchemaValidator.TryValidate("{ nope", "{\"type\":\"object\"}");
            var notASchema = SchemaValidator.TryValidate("{}", "{\"type\":\"objet\"}");

            Assert.False(notJson.IsValid);
            Assert.StartsWith("Errore di parsing JSON: ", notJson.ErrorMessages.Single(), StringComparison.Ordinal);
            Assert.False(notASchema.IsValid);
            Assert.NotEmpty(notASchema.ErrorMessages);
        }

        [Fact]
        public void The_instance_and_the_static_members_agree() {
            var validator = new SchemaValidator(ContractSchema);

            Assert.True(validator.TryValidate(Contract).IsValid);
            Assert.True(validator.TryValidate((object)new { Totale = "1" }).IsValid == SchemaValidator.TryValidate((object)new { Totale = "1" }, ContractSchema).IsValid);
            Assert.False(validator.TryValidate(typeof(int)).IsValid);
            validator.Validate(Contract);
        }

        [Fact]
        public void Schemas_validated_at_the_same_time_from_many_threads_keep_their_verdicts() {
            var schemas = new[] {
                ("{\"type\":\"string\"}", "\"a\"", "1"),
                ("{\"type\":\"integer\",\"minimum\":1}", "2", "0"),
                ("{\"type\":\"object\",\"required\":[\"a\"]}", "{\"a\":1}", "{}"),
                (ContractSchema, Contract, "{}"),
            };

            Parallel.For(0, 4_000, i => {
                var (schema, good, bad) = schemas[i % schemas.Length];
                Assert.True(SchemaValidator.TryValidate(good, schema).IsValid);
                Assert.False(SchemaValidator.TryValidate(bad, schema).IsValid);
            });
        }

        [Fact]
        public void The_engine_is_JsonSchema_Net_8_and_Newtonsoft_Json_Schema_is_gone() {
            var references = typeof(SchemaValidator).Assembly.GetReferencedAssemblies();

            Assert.DoesNotContain(references, r => r.Name == "Newtonsoft.Json.Schema");
            Assert.Contains(references, r => r.Name == "JsonSchema.Net" && r.Version!.Major == 8);
            Assert.Equal(8, typeof(JsonSchema).Assembly.GetName().Version!.Major);
        }
    }
}
