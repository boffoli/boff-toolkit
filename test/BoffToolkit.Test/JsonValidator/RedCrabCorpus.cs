using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using BoffToolkit.JsonValidator;

namespace BoffToolkit.Test.JsonValidator;

/// <summary>
/// One case of the corpus: an id, its group, and what it does, which returns the verdict and the first message.
/// </summary>
public sealed record CorpusItem(string Id, string Group, Func<(string Verdict, string Message)> Run);

/// <summary>
/// The corpus of RedCrab's schemas and documents (group "redcrab") and of engine edges that RedCrab does not use (group
/// "edge"), run through the public members of <see cref="SchemaValidator"/> only, so that the same file runs on Boff.Toolkit
/// 1.8.4 (Newtonsoft.Json.Schema) and on 1.9.0 (JsonSchema.Net). The verdicts of 1.8.4 are recorded in
/// <c>RedCrab/verdicts-1.8.4.tsv</c>.
/// </summary>
/// <remarks>
/// <c>root</c> is a folder with RedCrab's files at their paths in the RedCrab repository (a copy is in <c>RedCrab/</c>, taken
/// from RedCrab, branch fix/1.1.7 at d011951). Each payload type is checked against each payload schema as RedCrab does
/// it, with <see cref="SchemaValidator.Validate(Type, string)"/>.
/// </remarks>
public static class RedCrabCorpus {
    private const string R = "redcrab";
    private const string E = "edge";

    public static List<CorpusItem> Build(string root, int repetitions = 2) {
        var items = new List<CorpusItem>();
        string Read(string rel) => File.ReadAllText(Path.Combine(root, rel)); // strips a BOM, as RedCrab's StreamReader does

        void J(string id, string group, string schema, string doc) => items.Add(new CorpusItem(id, group, () => Verdict(SchemaValidator.TryValidate(doc, schema))));
        void V(string id, string group, string schema, string doc) => items.Add(new CorpusItem(id, group, () => Throwing(() => SchemaValidator.Validate(doc, schema))));
        void T(string id, string group, Type type, string schema) => items.Add(new CorpusItem(id, group, () => Verdict(SchemaValidator.TryValidate(type, schema))));
        void TV(string id, string group, Type type, string schema) => items.Add(new CorpusItem(id, group, () => Throwing(() => SchemaValidator.Validate(type, schema))));
        void O(string id, string group, object instance, string schema) => items.Add(new CorpusItem(id, group, () => Verdict(SchemaValidator.TryValidate(instance, schema))));
        void I(string id, string group, string schema, string doc) => items.Add(new CorpusItem(id, group, () => Verdict(new SchemaValidator(schema).TryValidate(doc))));

        // ---------------------------------------------------------------- the contract schema and the contracts
        var clusterSchemaPath = "src/Boundary/RedCrab.OperationContract/Json/Schemas/settings.cluster.schema.json";
        var clusterSchema = Read(clusterSchemaPath);
        var example = Read("src/Boundary/RedCrab.OperationContract/Json/Examples/settings.cluster.json");
        var contracts = new List<(string Name, string Text)> { ("example", example) };
        foreach (var f in Directory.GetFiles(Path.Combine(root, "samples"), "*.cluster.json").OrderBy(f => f, StringComparer.Ordinal)) {
            contracts.Add((Path.GetFileName(f), File.ReadAllText(f)));
        }
        contracts.Add(("TestCluster", TestClusterContract));
        foreach (var (name, text) in contracts) {
            J($"contract/{name}", R, clusterSchema, text);
            V($"contract/{name}/Validate", R, clusterSchema, text);
        }
        I("contract/example/instance-api", R, clusterSchema, example);
        J("contract/schema-with-BOM", E, "\uFEFF" + clusterSchema, example);
        J("contract/doc-with-BOM", E, clusterSchema, "\uFEFF" + example);
        // SettingsCompositionTests and ClusterContractTests variants
        J("contract/TestCluster/String-redeclared", R, clusterSchema,
            TestClusterContract.Replace("\"Payloads\": {", "\"Payloads\": { \"String\": { \"JsonSchema\": { \"type\": \"object\" } },", StringComparison.Ordinal));
        J("contract/TestCluster/lower-case-payload", R, clusterSchema,
            TestClusterContract.Replace("\"Payloads\": {", "\"Payloads\": { \"invoice\": { \"JsonSchema\": { \"type\": \"string\" } },", StringComparison.Ordinal));

        foreach (var (baseName, baseText) in new[] { ("example", example), ("TestCluster", TestClusterContract) }) {
            string Mut(Action<JsonObject> m) {
                var n = JsonNode.Parse(baseText)!.AsObject();
                m(n);
                return n.ToJsonString();
            }
            JsonObject Ops(JsonObject n) => n["OperationEndpoints"]!.AsObject();
            JsonObject FirstOp(JsonObject n) => Ops(n).First().Value!.AsObject();
            JsonObject FirstPayload(JsonObject n) => n["Payloads"]!.AsObject().First().Value!.AsObject();
            void C(string what, Action<JsonObject> m) => J($"contract/{baseName}/{what}", R, clusterSchema, Mut(m));

            foreach (var key in new[] { "NamingVersion", "ClusterName", "ConfigTimestampUtc", "Payloads", "OperationEndpoints" }) {
                C($"missing {key}", n => n.Remove(key));
            }
            C("unknown root key", n => n["Extra"] = 1);
            C("root key in other case", n => { var v = n["ClusterName"]!.GetValue<string>(); n.Remove("ClusterName"); n["clustername"] = v; });
            foreach (var (label, value) in new (string, JsonNode?)[] {
                         ("string", "1"), ("0", 0), ("1.0", JsonNode.Parse("1.0")), ("1.5", 1.5), ("-1", -1), ("2", 2),
                         ("big", JsonNode.Parse("123456789012345678901234567890")), ("null", null), ("true", true) }) {
                C($"NamingVersion {label}", n => n["NamingVersion"] = value?.DeepClone());
            }
            foreach (var name in ClusterNames) {
                C($"ClusterName {Show(name)}", n => n["ClusterName"] = name);
            }
            C("ClusterName number", n => n["ClusterName"] = 5);
            C("ClusterName null", n => n["ClusterName"] = null);
            foreach (var dt in DateTimes) {
                C($"ConfigTimestampUtc {Show(dt)}", n => n["ConfigTimestampUtc"] = dt);
            }
            C("ConfigTimestampUtc number", n => n["ConfigTimestampUtc"] = 20261223);
            C("Payloads empty", n => n["Payloads"] = new JsonObject());
            C("Payloads array", n => n["Payloads"] = new JsonArray());
            foreach (var key in PayloadKeys) {
                C($"payload key {Show(key)}", n => n["Payloads"]![key] = JsonNode.Parse("{\"JsonSchema\":{\"type\":\"object\"}}"));
            }
            C("payload without JsonSchema", n => n["Payloads"]!["P1"] = new JsonObject());
            C("payload with extra key", n => FirstPayload(n)["Note"] = "x");
            C("payload JsonSchema string", n => FirstPayload(n)["JsonSchema"] = "x");
            C("payload JsonSchema without type", n => FirstPayload(n)["JsonSchema"]!.AsObject().Remove("type"));
            C("payload JsonSchema type array", n => FirstPayload(n)["JsonSchema"]!["type"] = JsonNode.Parse("[\"string\",\"null\"]"));
            C("payload JsonSchema type number", n => FirstPayload(n)["JsonSchema"]!["type"] = 1);
            C("payload JsonSchema format number", n => FirstPayload(n)["JsonSchema"]!["format"] = 1);
            C("payload JsonSchema format string", n => FirstPayload(n)["JsonSchema"]!["format"] = "date-time");
            C("payload JsonSchema properties array", n => FirstPayload(n)["JsonSchema"]!["properties"] = new JsonArray());
            C("payload JsonSchema property not object", n => FirstPayload(n)["JsonSchema"]!["properties"] = JsonNode.Parse("{\"A\":1}"));
            C("payload JsonSchema property boolean", n => FirstPayload(n)["JsonSchema"]!["properties"] = JsonNode.Parse("{\"A\":true}"));
            C("payload JsonSchema minLength string", n => FirstPayload(n)["JsonSchema"]!["minLength"] = "1");
            C("payload JsonSchema minLength 1.0", n => FirstPayload(n)["JsonSchema"]!["minLength"] = JsonNode.Parse("1.0"));
            C("payload JsonSchema maxLength 1.5", n => FirstPayload(n)["JsonSchema"]!["maxLength"] = 1.5);
            C("payload JsonSchema additionalProperties object", n => FirstPayload(n)["JsonSchema"]!["additionalProperties"] = new JsonObject());
            C("payload JsonSchema additionalProperties string", n => FirstPayload(n)["JsonSchema"]!["additionalProperties"] = "no");
            C("payload JsonSchema extra keyword", n => FirstPayload(n)["JsonSchema"]!["x-anything"] = new JsonArray(1, 2));
            C("OperationEndpoints empty", n => n["OperationEndpoints"] = new JsonObject());
            C("OperationEndpoints array", n => n["OperationEndpoints"] = new JsonArray());
            foreach (var key in PayloadKeys) {
                C($"operation key {Show(key)}", n => Ops(n)[key] = FirstOp(n).DeepClone());
            }
            foreach (var key in new[] { "Description", "RequestPayload", "ReplyPayload", "ErrorPayload" }) {
                C($"operation missing {key}", n => FirstOp(n).Remove(key));
                C($"operation {key} empty", n => FirstOp(n)[key] = "");
                C($"operation {key} number", n => FirstOp(n)[key] = 1);
            }
            C("operation extra key", n => FirstOp(n)["Channel"] = "x");
            C("operation not object", n => Ops(n)["Op2"] = "x");
            foreach (var key in OutcomeKeys) {
                C($"outcome key {Show(key)}", n => { var o = FirstOp(n); o["Outcomes"] ??= new JsonObject(); o["Outcomes"]![key] = "x"; });
            }
            C("outcome value empty", n => { var o = FirstOp(n); o["Outcomes"] = new JsonObject { ["not-found"] = "" }; });
            C("outcome value number", n => { var o = FirstOp(n); o["Outcomes"] = new JsonObject { ["not-found"] = 1 }; });
            C("Outcomes empty", n => FirstOp(n)["Outcomes"] = new JsonObject());
            C("Outcomes array", n => FirstOp(n)["Outcomes"] = new JsonArray());
            foreach (var p in new[] { "RequestPartitions", "ReplyPartitions" }) {
                foreach (var (label, value) in new (string, JsonNode?)[] {
                             ("0", 0), ("1", 1), ("64", 64), ("-1", -1), ("1.0", JsonNode.Parse("1.0")), ("1.5", 1.5), ("string", "1"), ("null", null) }) {
                    C($"{p} {label}", n => FirstOp(n)[p] = value?.DeepClone());
                }
                C($"{p} missing", n => FirstOp(n).Remove(p));
            }
        }
        // Text-level forms of a contract
        J("contract/not JSON", R, clusterSchema, "{ nope");
        J("contract/empty text", R, clusterSchema, "");
        J("contract/whitespace", R, clusterSchema, "   ");
        J("contract/null", R, clusterSchema, "null");
        J("contract/array", R, clusterSchema, "[]");
        J("contract/string", R, clusterSchema, "\"x\"");
        J("contract/truncated", R, clusterSchema, example[..(example.Length / 2)]);
        J("contract/trailing text", R, clusterSchema, example + " x");
        J("contract/two documents", R, clusterSchema, example + example);
        J("contract/comments", E, clusterSchema, "/* c */" + example + "// end");
        J("contract/trailing comma", E, clusterSchema, example.TrimEnd().TrimEnd('}') + ", }");
        J("contract/single quotes", E, clusterSchema, example.Replace("\"ClusterName\"", "'ClusterName'", StringComparison.Ordinal));
        J("contract/unquoted name", E, clusterSchema, example.Replace("\"ClusterName\"", "ClusterName", StringComparison.Ordinal));
        J("contract/duplicate key last valid", E, clusterSchema, example.TrimStart().Insert(1, "\"ClusterName\": \"bad name\","));
        J("contract/duplicate key last invalid", E, clusterSchema, example.TrimEnd().TrimEnd('}') + ", \"ClusterName\": \"bad name\" }");

        // ---------------------------------------------------------------- the standard payloads
        var stdSchema = Read("src/Boundary/RedCrab.OperationContract/Catalog/Json/Schemas/standard-payloads.schema.json");
        var stdPayloads = Read("src/Boundary/RedCrab.OperationContract/Catalog/Json/standard-payloads.json");
        J("standard/embedded", R, stdSchema, stdPayloads);
        V("standard/embedded/Validate", R, stdSchema, stdPayloads);
        J("standard/explicit catalogue", R, stdSchema,
            "{ \"Payloads\": { \"String\": { \"JsonSchema\": { \"$schema\": \"https://json-schema.org/draft-07/schema#\", \"title\": \"StringOfThisCatalogue\", \"type\": \"string\" } } } }");
        J("standard/bad catalogue NoSchema", R, stdSchema, "{ \"Payloads\": { \"String\": { \"NoSchema\": \"x\" } } }");
        J("standard/SettingsComposition catalogue", R, stdSchema, SettingsCatalogue);
        J("standard/SettingsComposition catalogue without String", R, stdSchema,
            SettingsCatalogue.Replace("\"String\": { \"JsonSchema\": { \"type\": \"string\" } },", "", StringComparison.Ordinal));
        {
            string Mut(Action<JsonObject> m) {
                var n = JsonNode.Parse(stdPayloads)!.AsObject();
                m(n);
                return n.ToJsonString();
            }
            JsonObject Pl(JsonObject n) => n["Payloads"]!.AsObject();
            void S(string what, Action<JsonObject> m) => J($"standard/{what}", R, stdSchema, Mut(m));
            S("missing Payloads", n => n.Remove("Payloads"));
            S("Payloads empty", n => n["Payloads"] = new JsonObject());
            S("unknown root key", n => n["Extra"] = true);
            S("payload without JsonSchema", n => Pl(n)["X"] = new JsonObject());
            S("payload extra key", n => Pl(n)["String"]!["Note"] = 1);
            S("JsonSchema without type", n => Pl(n)["String"]!["JsonSchema"]!.AsObject().Remove("type"));
            S("JsonSchema type array", n => Pl(n)["String"]!["JsonSchema"]!["type"] = JsonNode.Parse("[\"string\"]"));
            S("JsonSchema minLength string", n => Pl(n)["Char"]!["JsonSchema"]!["minLength"] = "1");
            S("JsonSchema additionalProperties schema", n => Pl(n)["NoPayload"]!["JsonSchema"]!["additionalProperties"] = new JsonObject());
            S("JsonSchema properties member array", n => Pl(n)["RedCrabError"]!["JsonSchema"]!["properties"]!["Code"] = new JsonArray());
            S("payload key with space", n => Pl(n)["bad key"] = JsonNode.Parse("{\"JsonSchema\":{\"type\":\"string\"}}"));
        }

        // ---------------------------------------------------------------- payload schemas: standard and of the contracts
        var payloadSchemas = new List<(string Id, string Schema)>();
        using (var doc = JsonDocument.Parse(stdPayloads)) {
            foreach (var p in doc.RootElement.GetProperty("Payloads").EnumerateObject()) {
                payloadSchemas.Add(($"std:{p.Name}", p.Value.GetProperty("JsonSchema").GetRawText()));
            }
        }
        foreach (var (name, text) in contracts) {
            using var doc = JsonDocument.Parse(text);
            foreach (var p in doc.RootElement.GetProperty("Payloads").EnumerateObject()) {
                var id = $"{p.Name}";
                if (payloadSchemas.All(s => s.Id != id)) {
                    payloadSchemas.Add((id, p.Value.GetProperty("JsonSchema").GetRawText()));
                }
            }
        }
        payloadSchemas.Add(("fake:object", "{\"type\":\"object\"}"));
        payloadSchemas.Add(("fake:integer", "{\"type\":\"integer\"}"));

        // type checks, as RedCrab does them (Validate(Type, schema)), twice each: the sample is random
        foreach (var (sid, schema) in payloadSchemas) {
            foreach (var type in PayloadTypes) {
                for (var rep = 1; rep <= repetitions; rep++) {
                    TV($"type/{TypeName(type)} vs {sid}#{rep}", R, type, schema);
                }
            }
        }
        // the same checks through TryValidate(Type, schema), against the payload of an invoice
        foreach (var type in PayloadTypes) {
            T($"type-try/{TypeName(type)} vs Invoice", R, type, payloadSchemas.Single(s => s.Id == "Invoice").Schema);
        }
        // values against the payload schemas
        foreach (var (sid, schema) in payloadSchemas) {
            foreach (var (label, value) in Values) {
                J($"value/{label} vs {sid}", R, schema, value);
            }
        }
        foreach (var dt in DateTimes) {
            J($"value/date-time {Show(dt)} vs std:DateTime", R, payloadSchemas.Single(s => s.Id == "std:DateTime").Schema, JsonSerializer.Serialize(dt));
        }
        // object instances, as Validate(object) serializes them
        var invoice = payloadSchemas.Single(s => s.Id == "Invoice").Schema;
        O("object/Invoice ok", R, new Invoice("1.00"), invoice);
        O("object/Invoice null Total", R, new Invoice(null!), invoice);
        O("object/Fattura wrong", R, new FatturaWrong(1), payloadSchemas.Single(s => s.Id == "Fattura").Schema);
        O("object/CarDetails null Color", R, new CarDetailsReply("a", "b", 2020, null), payloadSchemas.Single(s => s.Id == "CarDetails").Schema);
        O("object/DateTime now", R, new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Unspecified), payloadSchemas.Single(s => s.Id == "std:DateTime").Schema);
        O("object/DateTime utc", R, new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc), payloadSchemas.Single(s => s.Id == "std:DateTime").Schema);
        O("object/DateTime local", R, new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Local), payloadSchemas.Single(s => s.Id == "std:DateTime").Schema);
        O("object/DateTimeOffset", R, new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.FromHours(5)), payloadSchemas.Single(s => s.Id == "std:DateTime").Schema);
        O("object/char combining", R, "e\u0301", payloadSchemas.Single(s => s.Id == "std:Char").Schema);
        O("object/char emoji", R, "\U0001F600", payloadSchemas.Single(s => s.Id == "std:Char").Schema);

        // ---------------------------------------------------------------- the generator's decisions manifest
        var manifestSchema = Read("tools/RedCrab.Tools.Generator/docs/redcrab.codegen.decisions.schema.json");
        var strictManifestSchema = Close(JsonNode.Parse(manifestSchema)!).ToJsonString();
        var manifests = Directory.EnumerateFiles(Path.Combine(root, "samples"), "redcrab.codegen.decisions.json", SearchOption.AllDirectories)
            .Where(p => !p.Contains("/bin/", StringComparison.Ordinal) && !p.Contains("/obj/", StringComparison.Ordinal))
            .OrderBy(p => p, StringComparer.Ordinal).ToList();
        foreach (var m in manifests) {
            var rel = Path.GetRelativePath(root, m);
            var text = File.ReadAllText(m);
            J($"manifest/{rel}", R, manifestSchema, text);
            J($"manifest/{rel} strict", R, strictManifestSchema, text);
            var node = JsonNode.Parse(text)!.AsObject();
            foreach (var prop in node.Select(p => p.Key).ToList()) {
                var n1 = JsonNode.Parse(text)!.AsObject();
                n1.Remove(prop);
                J($"manifest/{rel} missing {prop}", R, manifestSchema, n1.ToJsonString());
                var n2 = JsonNode.Parse(text)!.AsObject();
                n2[prop] = 12345;
                J($"manifest/{rel} {prop} as number", R, manifestSchema, n2.ToJsonString());
                J($"manifest/{rel} {prop} as number strict", R, strictManifestSchema, n2.ToJsonString());
            }
            var n3 = JsonNode.Parse(text)!.AsObject();
            n3["Unknown"] = "x";
            J($"manifest/{rel} unknown key", R, manifestSchema, n3.ToJsonString());
            J($"manifest/{rel} unknown key strict", R, strictManifestSchema, n3.ToJsonString());
            foreach (var (path, label) in Leaves(node)) {
                var n4 = JsonNode.Parse(text)!;
                SetAt(n4, path, JsonValue.Create(true));
                J($"manifest/{rel} {label} as true", R, manifestSchema, n4.ToJsonString());
                var n5 = JsonNode.Parse(text)!;
                SetAt(n5, path, JsonValue.Create("x"));
                J($"manifest/{rel} {label} as string", R, strictManifestSchema, n5.ToJsonString());
            }
        }
        J("manifest/not an object", R, manifestSchema, "[]");
        J("manifest/empty object", R, manifestSchema, "{}");

        // ---------------------------------------------------------------- edges RedCrab does not use
        var edges = new (string Label, string Schema, string Doc)[] {
            ("$ref sibling, no $schema", "{\"definitions\":{\"s\":{\"type\":\"string\"}},\"$ref\":\"#/definitions/s\",\"minLength\":5}", "\"ab\""),
            ("$ref sibling, draft-07 http", "{\"$schema\":\"http://json-schema.org/draft-07/schema#\",\"definitions\":{\"s\":{\"type\":\"string\"}},\"$ref\":\"#/definitions/s\",\"minLength\":5}", "\"ab\""),
            ("$ref sibling, draft-07 https", "{\"$schema\":\"https://json-schema.org/draft-07/schema#\",\"definitions\":{\"s\":{\"type\":\"string\"}},\"$ref\":\"#/definitions/s\",\"minLength\":5}", "\"ab\""),
            ("$ref nested ok", "{\"definitions\":{\"s\":{\"type\":\"string\"}},\"properties\":{\"a\":{\"$ref\":\"#/definitions/s\"}}}", "{\"a\":\"x\"}"),
            ("$ref nested bad", "{\"definitions\":{\"s\":{\"type\":\"string\"}},\"properties\":{\"a\":{\"$ref\":\"#/definitions/s\"}}}", "{\"a\":1}"),
            ("$ref unresolvable", "{\"$ref\":\"#/definitions/none\"}", "1"),
            ("$ref external", "{\"$ref\":\"https://example.invalid/s.json\"}", "1"),
            ("draft-04 $schema", "{\"$schema\":\"http://json-schema.org/draft-04/schema#\",\"type\":\"integer\",\"maximum\":5}", "3"),
            ("draft-04 exclusiveMaximum boolean", "{\"$schema\":\"http://json-schema.org/draft-04/schema#\",\"type\":\"integer\",\"maximum\":5,\"exclusiveMaximum\":true}", "5"),
            ("draft-06 $schema", "{\"$schema\":\"http://json-schema.org/draft-06/schema#\",\"type\":\"integer\"}", "3"),
            ("draft-07 without #", "{\"$schema\":\"http://json-schema.org/draft-07/schema\",\"type\":\"integer\"}", "3"),
            ("https draft-07 without #", "{\"$schema\":\"https://json-schema.org/draft-07/schema\",\"type\":\"integer\"}", "3"),
            ("2019-09 $schema", "{\"$schema\":\"https://json-schema.org/draft/2019-09/schema\",\"type\":\"integer\"}", "3"),
            ("2020-12 $schema", "{\"$schema\":\"https://json-schema.org/draft/2020-12/schema\",\"type\":\"integer\"}", "3"),
            ("unknown $schema", "{\"$schema\":\"https://example.com/my-meta\",\"type\":\"integer\"}", "3"),
            ("dependentRequired no $schema", "{\"dependentRequired\":{\"a\":[\"b\"]}}", "{\"a\":1}"),
            ("unevaluatedProperties no $schema", "{\"properties\":{\"a\":{}},\"unevaluatedProperties\":false}", "{\"a\":1,\"b\":2}"),
            ("dependencies", "{\"dependencies\":{\"a\":[\"b\"]}}", "{\"a\":1}"),
            ("if then else", "{\"if\":{\"type\":\"integer\"},\"then\":{\"minimum\":10},\"else\":{\"type\":\"string\"}}", "5"),
            ("const", "{\"const\":1}", "1.0"),
            ("enum 1 vs 1.0", "{\"enum\":[1]}", "1.0"),
            ("uniqueItems 1 vs 1.0", "{\"uniqueItems\":true}", "[1,1.0]"),
            ("integer 1.0", "{\"type\":\"integer\"}", "1.0"),
            ("integer 1e2", "{\"type\":\"integer\"}", "1e2"),
            ("integer big", "{\"type\":\"integer\"}", "123456789012345678901234567890"),
            ("integer big max", "{\"type\":\"integer\",\"maximum\":10}", "123456789012345678901234567890"),
            ("multipleOf 0.1", "{\"multipleOf\":0.1}", "0.3"),
            ("multipleOf 0.01", "{\"multipleOf\":0.01}", "19.99"),
            ("items tuple", "{\"type\":\"array\",\"items\":[{\"type\":\"string\"}],\"additionalItems\":false}", "[\"a\",1]"),
            ("contains", "{\"contains\":{\"type\":\"integer\"}}", "[\"a\"]"),
            ("patternProperties", "{\"patternProperties\":{\"^x-\":{\"type\":\"integer\"}}}", "{\"x-a\":\"s\"}"),
            ("boolean schema true", "true", "{}"),
            ("boolean schema false", "false", "{}"),
            ("empty schema", "{}", "[1,2]"),
            ("not", "{\"not\":{\"type\":\"string\"}}", "\"a\""),
            ("oneOf both", "{\"oneOf\":[{\"type\":\"integer\"},{\"minimum\":0}]}", "1"),
            ("anyOf none", "{\"anyOf\":[{\"type\":\"string\"},{\"type\":\"boolean\"}]}", "1"),
            ("pattern \\d Arabic-Indic", "{\"type\":\"string\",\"pattern\":\"^\\\\d+$\"}", "\"\u0663\""),
            ("pattern \\w accented", "{\"type\":\"string\",\"pattern\":\"^\\\\w+$\"}", "\"caff\u00e8\""),
            ("pattern $ before newline", "{\"type\":\"string\",\"pattern\":\"^abc$\"}", "\"abc\\n\""),
            ("pattern lookahead end", "{\"type\":\"string\",\"pattern\":\"^abc(?![\\\\s\\\\S])\"}", "\"abc\\n\""),
            ("pattern \\p{L}", "{\"type\":\"string\",\"pattern\":\"^\\\\p{L}+$\"}", "\"caff\u00e8\""),
            ("pattern lookbehind", "{\"type\":\"string\",\"pattern\":\"(?<=a)b\"}", "\"ab\""),
            ("pattern invalid, string", "{\"type\":\"string\",\"pattern\":\"([a-z\"}", "\"ab\""),
            ("pattern invalid, number", "{\"pattern\":\"([a-z\"}", "1"),
            ("minLength combining", "{\"type\":\"string\",\"minLength\":2}", "\"e\u0301\""),
            ("maxLength combining", "{\"type\":\"string\",\"maxLength\":1}", "\"e\u0301\""),
            ("maxLength emoji", "{\"type\":\"string\",\"maxLength\":1}", "\"\\uD83D\\uDE00\""),
            ("maxLength flag", "{\"type\":\"string\",\"maxLength\":1}", "\"\\uD83C\\uDDEE\\uD83C\\uDDF9\""),
            ("type unknown name", "{\"type\":\"strin\"}", "\"a\""),
            ("minLength negative", "{\"minLength\":-1}", "\"a\""),
            ("required not array", "{\"required\":\"a\"}", "{}"),
            ("schema not JSON", "{ nope", "1"),
            ("schema trailing text", "{} x", "1"),
            ("schema trailing comment", "{} // c", "1"),
            ("schema with comments", "{ /* c */ \"type\": \"integer\" }", "1"),
            ("schema single quotes", "{ 'type': 'integer' }", "1"),
            ("schema date string", "{\"const\":\"2026-12-23T10:00:00Z\"}", "\"2026-12-23T10:00:00Z\""),
            ("schema enum date", "{\"enum\":[\"2026-12-23T10:00:00.000Z\"]}", "\"2026-12-23T10:00:00.000Z\""),
            ("pattern on a date string", "{\"type\":\"string\",\"pattern\":\"\\\\.000Z$\"}", "\"2026-12-23T10:00:00.000Z\""),
            ("maxLength on a date string", "{\"type\":\"string\",\"maxLength\":20}", "\"2026-12-23T10:00:00.000Z\""),
            ("format unknown", "{\"format\":\"int32\"}", "\"x\""),
            ("format on number", "{\"format\":\"date-time\"}", "1"),
            ("format color bad", "{\"format\":\"color\"}", "\"notacolor\""),
            ("format color ok", "{\"format\":\"color\"}", "\"#ff0000\""),
        };
        foreach (var (label, schema, doc) in edges) {
            J($"edge/{label}", E, schema, doc);
        }
        var formats = new (string Format, string[] Values)[] {
            ("date", new[] { "2026-12-23", "2026-02-30", "2026-12-23T00:00:00Z", "26-12-23", "2026-1-2", " 2026-12-23" }),
            ("time", new[] { "10:00:00", "10:00:00Z", "10:00:00+01:00", "10:00", "24:00:00", "25:00:00", "10:00:00.5" }),
            ("email", new[] { "a@b.c", "a@b", "not-an-email", "a b@c.d", "\u00e0@b.it", "\"a\"@b.it" }),
            ("uri", new[] { "https://example.com/a?b#c", "/relative", "example.com", "urn:isbn:123", "http://ex ample.com" }),
            ("uri-reference", new[] { "/relative", "#frag", "https://x", "a b" }),
            ("ipv4", new[] { "127.0.0.1", "256.0.0.1", "1.2.3", "01.2.3.4", " 1.2.3.4", "+1.2.3.4" }),
            ("ipv6", new[] { "::1", "fe80::1", "1:2:3:4:5:6:7:8", "1::2::3", "::ffff:1.2.3.4" }),
            ("hostname", new[] { "example.com", "-bad.com", "a_b.com", "example.com.", "x" }),
            ("uuid", new[] { "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "3f2504e04f8911d39a0c0305e82c3301", "{3f2504e0-4f89-11d3-9a0c-0305e82c3301}", "nope" }),
            ("regex", new[] { "^a+$", "([a-z", "(?<=a)b" }),
            ("json-pointer", new[] { "/a/b", "a/b", "", "/a~2" }),
            ("uri-template", new[] { "http://x/{id}", "http://x/{id" }),
            ("duration", new[] { "P1D", "PT1H", "1D", "P" }),
            ("utc-millisec", new[] { "123", "1.5", "x" }),
            ("idn-email", new[] { "nope" }),
            ("idn-hostname", new[] { "-nope-" }),
            ("iri", new[] { "nope nope" }),
            ("relative-json-pointer", new[] { "nope" }),
        };
        foreach (var (format, values) in formats) {
            foreach (var value in values) {
                J($"format/{format} {Show(value)}", E, $"{{\"type\":\"string\",\"format\":\"{format}\"}}", JsonSerializer.Serialize(value));
            }
        }
        foreach (var dt in DateTimes) {
            J($"format/date-time no $schema {Show(dt)}", R, "{\"type\":\"string\",\"format\":\"date-time\"}", JsonSerializer.Serialize(dt));
        }
        return items;
    }

    private static (string, string) Verdict(ValidationResult result) =>
        (result.IsValid ? "valid" : "invalid", result.ErrorMessages.FirstOrDefault() ?? "");

    private static (string, string) Throwing(Action action) {
        try {
            action();
            return ("ok", "");
        }
        catch (Exception ex) {
            return ("THROWS:" + ex.GetType().FullName, ex.Message);
        }
    }

    private static string Show(string s) => s.Length > 40 ? JsonSerializer.Serialize(s[..20]) + $"...({s.Length} chars)" : JsonSerializer.Serialize(s);

    private static string TypeName(Type t) => t.IsGenericType
        ? $"{t.Name.Split('`')[0]}<{string.Join(",", t.GetGenericArguments().Select(TypeName))}>"
        : t.IsArray ? TypeName(t.GetElementType()!) + "[]" : t.Name;

    private static JsonNode Close(JsonNode node) {
        if (node is JsonObject obj) {
            if (obj["properties"] is JsonObject && obj["additionalProperties"] is not JsonObject) {
                obj["additionalProperties"] = false;
            }
            foreach (var child in obj.Select(p => p.Value).OfType<JsonNode>().ToArray()) {
                Close(child);
            }
        }
        else if (node is JsonArray array) {
            foreach (var child in array.OfType<JsonNode>().ToArray()) {
                Close(child);
            }
        }
        return node;
    }

    private static IEnumerable<(List<object> Path, string Label)> Leaves(JsonNode node, List<object>? path = null) {
        path ??= new List<object>();
        switch (node) {
            case JsonObject o:
                foreach (var p in o) {
                    if (p.Value is null) {
                        continue;
                    }
                    foreach (var leaf in Leaves(p.Value, new List<object>(path) { p.Key })) {
                        yield return leaf;
                    }
                }
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count && i < 2; i++) {
                    if (a[i] is null) {
                        continue;
                    }
                    foreach (var leaf in Leaves(a[i]!, new List<object>(path) { i })) {
                        yield return leaf;
                    }
                }
                break;
            default:
                yield return (path, string.Join("/", path));
                break;
        }
    }

    private static void SetAt(JsonNode root, List<object> path, JsonNode value) {
        var node = root;
        for (var i = 0; i < path.Count - 1; i++) {
            node = path[i] is string k ? node[k]! : node[(int)path[i]]!;
        }
        if (path[^1] is string key) {
            node[key] = value;
        }
        else {
            node[(int)path[^1]] = value;
        }
    }

    private static readonly string[] ClusterNames = [
        "a", "abc", "A.b-c_d", "1abc", "abc\n", "abc\r\n", "abc ", " abc", "abc def", ".abc", "-abc", "_abc", "", "caff\u00e8",
        "a/b", "a:b", "\u0663abc", "abc\u00a0", new string('a', 1000), "a..b", "a\tb",
    ];

    private static readonly string[] PayloadKeys = [
        "P1", "p.1-x_y", "bad key", "Fattura\n", "", ".x", "-x", "x\u00e8", "9", "a b",
    ];

    private static readonly string[] OutcomeKeys = [
        "not-found", "stock.out-of-range", "a1-b2.c3", "a", "Not-Found", "a--b", "a.", "-a", "a b", "a\n", "1a", "a.1b", "a.b.c", "a_b", "",
    ];

    internal static readonly string[] DateTimes = [
        "2026-12-23T10:00:00Z", "2026-12-23T10:00:00z", "2026-12-23t10:00:00Z", "2026-12-23T10:00:00", "2026-12-23T10:00:00+01:00",
        "2026-12-23T10:00:00-05:30", "2026-12-23T10:00:00+0100", "2026-12-23T10:00:00+01", "2026-12-23T10:00:00.1Z",
        "2026-12-23T10:00:00.1234567Z", "2026-12-23T10:00:00.12345678Z", "2026-12-23T10:00:00.Z", "2026-12-23T10:00Z",
        "2026-12-23 10:00:00Z", "2026-12-23", "10:00:00", "2026-02-29T00:00:00Z", "2024-02-29T00:00:00Z", "2026-13-01T00:00:00Z",
        "2026-00-10T00:00:00Z", "0000-01-01T00:00:00Z", "0001-01-01T00:00:00Z", "9999-12-31T23:59:59.9999999Z",
        "2026-12-23T24:00:00Z", "2026-12-23T24:00:01Z", "2026-12-23T23:60:00Z", "2026-12-23T23:59:60Z", "2026-12-23T10:00:00+25:00",
        "2026-12-23T10:00:00+99:99", "2026-12-23T10:00:00+01:", "2026-12-23T10:00:00+1", "2026-12-23T10:00:0012",
        "2026-12-23T10:00:00:30", " 2026-12-23T10:00:00Z", "2026-12-23T10:00:00Z ", "2026-12-23T10:00:00ZZ", "nope", "",
        "2026-1-2T3:4:5Z", "\uff12\uff10\uff12\uff16-12-23T10:00:00Z", "2026-12-23T10:00:00.000+01:00", "/Date(1356998400000)/",
        "\\/Date(1356998400000)\\/", "2026-12-23T10:00:00.1234567+01:00", "2026-12-23T10:00:00-00:00", "2026-12-23T10:00:00GMT",
        "2026-12-23T10:00:00 +01:00", "2026-12-23T10:00:00.5-08:00", "2026-12-23T24:00:00.000Z", "2026-12-23T24:00:00.5Z",
        "2026-12-23T10:00:00." + new string('1', 256), "2026-12-23T10:00:00." + new string('1', 258), "2026-12-23T10:00:00.1+01:30",
        "2026-06-15T10:00:00.0000000", "2026-06-15T10:00:00.0000000+02:00", "2026-12-23T10:00:00-0000", "2026-12-23T10:00:00+01:0",
    ];

    private static readonly (string Label, string Json)[] Values = [
        ("string", "\"abc\""), ("empty string", "\"\""), ("one char", "\"a\""), ("combining char", "\"e\\u0301\""),
        ("emoji", "\"\\uD83D\\uDE00\""), ("int", "42"), ("negative", "-7"), ("int 1.0", "1.0"), ("float", "3.25"),
        ("big int", "3000000000"), ("huge int", "123456789012345678901234567890"), ("true", "true"), ("null", "null"),
        ("empty object", "{}"), ("empty array", "[]"), ("date-time string", "\"2026-12-23T10:00:00Z\""),
        ("date-time no offset", "\"2026-12-23T10:00:00\""),
        ("Fattura ok", "{\"Totale\":\"1.00\"}"), ("Fattura int", "{\"Totale\":1}"), ("Fattura extra", "{\"Totale\":\"1\",\"Note\":\"x\"}"),
        ("Invoice ok", "{\"Total\":\"1.00\"}"), ("Invoice null", "{\"Total\":null}"),
        ("RedCrabError ok", "{\"Code\":\"not-found\",\"Message\":\"m\",\"Details\":null}"), ("RedCrabError no Message", "{\"Code\":\"c\"}"),
        ("RedCrabError empty Code", "{\"Code\":\"\",\"Message\":\"m\"}"), ("RedCrabError Details number", "{\"Code\":\"c\",\"Message\":\"m\",\"Details\":1}"),
        ("CarDetails ok", "{\"Make\":\"a\",\"Model\":\"b\",\"Year\":2020,\"Color\":\"red\"}"), ("CarDetails no Color", "{\"Make\":\"a\",\"Model\":\"b\",\"Year\":2020}"),
        ("CarDetails null Color", "{\"Make\":\"a\",\"Model\":\"b\",\"Year\":2020,\"Color\":null}"), ("CarDetails Year string", "{\"Make\":\"a\",\"Model\":\"b\",\"Year\":\"2020\"}"),
        ("CarDetails Year 2020.0", "{\"Make\":\"a\",\"Model\":\"b\",\"Year\":2020.0}"),
        ("VehicleStatus ok", "{\"Plate\":\"AB123CD\",\"Odometer\":10,\"Status\":\"ok\"}"), ("VehicleStatus Odometer big", "{\"Plate\":\"p\",\"Odometer\":3000000000,\"Status\":\"ok\"}"),
        ("QuoteRequest ok", "{\"CarId\":1,\"Days\":2}"), ("QuoteRequest lower-case keys", "{\"carId\":1,\"days\":2}"),
        ("Quote ok", "{\"CarId\":1,\"Days\":2,\"DailyRate\":3,\"Total\":6}"), ("RateCard ok", "{\"Currency\":\"EUR\",\"DailyRate\":3,\"MaxDays\":7}"),
        ("QuoteDelivery ok", "{\"CarId\":1,\"Days\":2,\"Email\":\"a@b.c\"}"), ("QuoteDelivery no Email", "{\"CarId\":1,\"Days\":2}"),
    ];

    private static readonly Type[] PayloadTypes = [
        typeof(string), typeof(int), typeof(long), typeof(short), typeof(byte), typeof(sbyte), typeof(uint), typeof(float), typeof(double),
        typeof(decimal), typeof(bool), typeof(char), typeof(DateTime), typeof(DateTimeOffset), typeof(Guid), typeof(TimeSpan),
        typeof(int?), typeof(string[]), typeof(List<int>), typeof(Dictionary<string, int>), typeof(Uri), typeof(Kind),
        typeof(Fattura), typeof(FatturaWrong), typeof(FatturaExtra), typeof(Invoice), typeof(RedCrabErrorLike), typeof(CarDetailsReply),
        typeof(VehicleStatus), typeof(QuoteRequest), typeof(Quote), typeof(RateCard), typeof(QuoteDelivery), typeof(WrongQuote),
        typeof(NoPayloadLike), typeof(object),
    ];

    private const string TestClusterContract =
        """
        {
          "NamingVersion": 1,
          "ClusterName": "test-cluster",
          "ConfigTimestampUtc": "2026-01-01T00:00:00Z",
          "Payloads": {
            "Invoice": {
              "JsonSchema": {
                "$schema": "https://json-schema.org/draft-07/schema#",
                "title": "Invoice",
                "type": "object",
                "properties": {
                  "Total": { "type": "string" }
                },
                "required": [ "Total" ],
                "additionalProperties": false
              }
            }
          },
          "OperationEndpoints": {
            "WithInputReturns": {
              "Description": "An invoice, from a string id.",
              "RequestPayload": "String",
              "ReplyPayload": "Invoice",
              "ErrorPayload": "RedCrabError",
              "Outcomes": {
                "not-found": "No invoice for the given id.",
                "archived": "The invoice exists but is archived."
              },
              "RequestPartitions": 1,
              "ReplyPartitions": 1
            },
            "WithInputNoReturn": {
              "Description": "A command with a string input and no output.",
              "RequestPayload": "String",
              "ReplyPayload": "NoPayload",
              "ErrorPayload": "RedCrabError",
              "RequestPartitions": 1,
              "ReplyPartitions": 1
            },
            "NoInputReturns": {
              "Description": "An invoice, with no input.",
              "RequestPayload": "NoPayload",
              "ReplyPayload": "Invoice",
              "ErrorPayload": "RedCrabError",
              "RequestPartitions": 1,
              "ReplyPartitions": 1
            },
            "NoInputNoReturn": {
              "Description": "A command with no input and no output.",
              "RequestPayload": "NoPayload",
              "ReplyPayload": "NoPayload",
              "ErrorPayload": "RedCrabError",
              "RequestPartitions": 1,
              "ReplyPartitions": 1
            }
          }
        }
        """;

    private const string SettingsCatalogue =
        """
        {
          "Payloads": {
            "NoPayload": { "JsonSchema": { "type": "object", "properties": {}, "additionalProperties": false } },
            "String": { "JsonSchema": { "type": "string" } },
            "RedCrabError": { "JsonSchema": { "type": "object", "properties": { "Code": { "type": "string", "minLength": 1 }, "Message": { "type": "string" }, "Details": { "type": [ "string", "null" ] } }, "required": [ "Code", "Message" ], "additionalProperties": false } }
          }
        }
        """;
}

public enum Kind { A, B }
public sealed record Fattura(string Totale);
public sealed record FatturaWrong(int Totale);
public sealed record FatturaExtra(string Totale, string Note);
public class Invoice {
    public string Total { get; set; }
    public Invoice(string total) { Total = total; }
}
public sealed record RedCrabErrorLike(string Code, string Message, string? Details);
public sealed record CarDetailsReply(string Make, string Model, int Year, string? Color);
public sealed record VehicleStatus(string Plate, int Odometer, string Status);
public sealed record QuoteRequest(int CarId, int Days);
public sealed record Quote(int CarId, int Days, int DailyRate, int Total);
public sealed record RateCard(string Currency, int DailyRate, int MaxDays);
public sealed record QuoteDelivery(int CarId, int Days, string Email);
public sealed record WrongQuote(string CarId, int Days);
public sealed class NoPayloadLike { }
