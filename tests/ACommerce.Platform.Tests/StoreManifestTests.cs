using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using ACommerce.Kit.Theme;
using ACommerce.Platform.Manifests;
using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Capabilities;
using ACommerce.Templates.Customer.Marketplace.Services.Composition;
using ACommerce.Templates.Customer.Marketplace.Services.Deals;
using ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using ACommerce.Templates.Customer.Marketplace.Services.Manifests;
using Xunit;

namespace ACommerce.Platform.Tests;

public class StoreManifestTests
{
    private const string BaseManifestJson = """
    {
      "schemaVersion": 1,
      "store": {
        "slug": "demo",
        "label": { "ar": "متجر تجريبي", "en": "Demo store" }
      },
      "capabilities": [
        { "key": "notifications", "providers": ["notifications_email"] },
        { "key": "sms", "providers": ["sms_twilio_primary"] },
        { "key": "payments", "providers": ["moyasar_api"] }
      ],
      "chain": {
        "pattern": "marketplace",
        "previewLabelAr": "معاينة عامة",
        "previewLabelEn": "Public preview",
        "stages": ["Offered", "Booked", "Confirmed", "Paid", "Shipping", "Delivered", "Reviewed"],
        "stageActors": { "Confirmed": "counterparty", "Delivered": "either" },
        "extraParties": [
          { "key": "partner_a", "labelAr": "شريك", "labelEn": "Partner" }
        ],
        "operationShippingProvider": null
      },
      "composition": {
        "layers": [
          {
            "kind": "store",
            "tokens": { "color.primary": "#0f766e", "radius.md": "12px" },
            "variants": { "listing.card": "detailed" },
            "content": { "hero.title": "مرحبا بكم", "hero.subtitle": "وصف المتجر" },
            "schema": {
              "color_choice": {
                "label": "اللون",
                "kind": "singleSelect",
                "required": true,
                "options": ["أحمر", "أزرق"]
              },
              "gift_note": {
                "label": "ملاحظة الهدية",
                "kind": "text",
                "required": false
              }
            }
          }
        ]
      }
    }
    """;

    private static readonly JsonSerializerOptions RelaxedJson = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static StoreManifestCatalog Catalog => StoreManifestCatalogFactory.Current;

    private static JsonObject Obj(JsonNode? node) => node!.AsObject();

    private static JsonArray Arr(JsonNode? node) => node!.AsArray();

    private static JsonObject Layer(JsonObject root) =>
        Arr(Obj(root["composition"])["layers"])[0]!.AsObject();

    private static JsonObject Cap(JsonObject root, string key) =>
        Arr(root["capabilities"])
            .Select(n => n!.AsObject())
            .First(o => (string)o["key"]! == key);

    private static string Base(Action<JsonObject>? mutate = null)
    {
        var root = JsonNode.Parse(BaseManifestJson)!.AsObject();
        mutate?.Invoke(root);
        return root.ToJsonString();
    }

    private static StoreManifestValidationResult Check(string json) =>
        StoreManifestValidator.Validate(json, Catalog);

    private static void AssertCode(StoreManifestValidationResult result, string code)
    {
        Assert.False(result.Ok, $"Expected refusal «{code}», but the manifest passed.");
        Assert.Contains(result.Violations, v => v.Code == code);
    }

    private static StoreManifestDocument Doc(string json) =>
        JsonSerializer.Deserialize<StoreManifestDocument>(json, RelaxedJson)!;

    private static (DocWorld World, StoreManifestRuntime Runtime) BuildRuntime()
    {
        var world = new DocWorld();
        var features = new TenantFeatureService(world.Store);
        var providers = new TenantProviderService(world.Store);
        var chains = new DealChainConfigService(world.Store, features, providers);
        var compositions = new StoreCompositionService(world.Store);
        return (world, new StoreManifestRuntime(
            world.Store, compositions, features, providers, chains));
    }

    private static IReadOnlyList<string> Strings(JsonNode? node) =>
        Arr(node).Select(n => (string)n!).ToList();

    private static IReadOnlyList<string> StringsAt(JsonNode? node, params string[] path)
    {
        var current = node;
        foreach (var segment in path)
            current = Obj(current)[segment];
        return Strings(current);
    }

    [Fact]
    public void Schema_accepts_valid_manifest_and_compiles_canonically()
    {
        var validation = Check(Base());

        Assert.True(validation.Ok,
            string.Join(" | ", validation.Violations.Select(v => $"{v.Code}@{v.Path}")));
        var compilation = StoreManifestCompiler.Compile(validation);
        Assert.True(compilation.Ok,
            string.Join(" | ", compilation.Violations.Select(v => $"{v.Code}@{v.Path}")));

        var compiled = compilation.Value!;
        Assert.Single(compiled.Layers);
        Assert.Equal("store:demo", compiled.Layers[0].Ref.Key);
        Assert.Equal("demo", compiled.Layers[0].Ref.StoreSlug);
        Assert.Equal("#0f766e", compiled.Layers[0].Tokens["color.primary"]);
        Assert.Equal("12px", compiled.Layers[0].Tokens["radius.md"]);
        Assert.Equal("detailed", compiled.Layers[0].Variants["listing.card"]);
        Assert.Equal("مرحبا بكم", compiled.Layers[0].Content["hero.title"]);

        var field = compiled.Layers[0].Schema["color_choice"];
        Assert.Equal(CompositionFieldKind.SingleSelect, field.Kind);
        Assert.True(field.Required);
        Assert.Equal(new[] { "أحمر", "أزرق" }, field.Options);

        Assert.Equal("marketplace", compiled.Chain.Pattern);
        Assert.Equal(
            new[] { "Offered", "Booked", "Confirmed", "Paid", "Shipping", "Delivered", "Reviewed" },
            compiled.Chain.Stages);
        Assert.Equal("counterparty", compiled.Chain.StageActors["Confirmed"]);
        Assert.Equal("either", compiled.Chain.StageActors["Delivered"]);
        Assert.Single(compiled.Chain.ExtraParties);
        Assert.Equal("partner_a", compiled.Chain.ExtraParties[0].Key);
        Assert.Null(compiled.Chain.OperationShippingProvider);

        Assert.Equal(
            new[] { "notifications", "payments", "sms" },
            compiled.Capabilities.Select(c => c.CapabilityKey));
        Assert.Equal(64, compiled.Hash.Length);
        Assert.Matches("^[0-9a-f]{64}$", compiled.Hash);
        Assert.Equal(compiled.Hash, StoreManifestCanonicalizer.HashJson(compiled.CanonicalJson));
    }

    [Fact]
    public void Validator_refuses_empty_invalid_duplicate_and_closed_schema_violations()
    {
        AssertCode(Check("   "), ManifestCodes.Empty);
        AssertCode(Check("{"), ManifestCodes.InvalidJson);

        AssertCode(Check(Base(r => r["unexpected"] = true)), ManifestCodes.SchemaInvalid);
        AssertCode(Check(Base(r => Obj(r["store"])["extra"] = "x")), ManifestCodes.SchemaInvalid);

        var duplicate = BaseManifestJson.Replace(
            "\"schemaVersion\": 1,",
            "\"schemaVersion\": 1,\n  \"schemaVersion\": 1,");
        Assert.NotEqual(BaseManifestJson, duplicate);
        AssertCode(Check(duplicate), ManifestCodes.DuplicateProperty);

        AssertCode(Check(Base(r => r["schemaVersion"] = 2)), ManifestCodes.SchemaInvalid);
        AssertCode(Check(Base(r => r.Remove("composition"))), ManifestCodes.SchemaInvalid);
        AssertCode(Check(Base(r => Obj(r["chain"])["stages"] = "Offered")),
            ManifestCodes.SchemaInvalid);
    }

    [Fact]
    public void Closed_schema_blocks_unknown_vocabularies_and_shape_rules()
    {
        AssertCode(Check(Base(r => Obj(Layer(r)["tokens"])["color.typo"] = "#000000")),
            ManifestCodes.SchemaInvalid);
        AssertCode(Check(Base(r => Obj(Layer(r)["variants"])["banner.size"] = "large")),
            ManifestCodes.SchemaInvalid);
        AssertCode(Check(Base(r => Obj(Layer(r)["content"])["hero.unknown"] = "x")),
            ManifestCodes.SchemaInvalid);
        AssertCode(Check(Base(r => Obj(Layer(r)["variants"])["listing.card"] = "unknown")),
            ManifestCodes.SchemaInvalid);

        AssertCode(Check(Base(r =>
        {
            var field = Obj(Obj(Layer(r)["schema"])["color_choice"]);
            field.Remove("options");
        })), ManifestCodes.SchemaInvalid);

        AssertCode(Check(Base(r =>
        {
            Obj(Obj(Layer(r)["schema"])["gift_note"])["options"] = new JsonArray("x");
        })), ManifestCodes.SchemaInvalid);

        AssertCode(Check(Base(r =>
        {
            Obj(Obj(Layer(r)["schema"])["gift_note"])["kind"] = "richText";
        })), ManifestCodes.SchemaInvalid);

        AssertCode(Check(Base(r =>
        {
            Obj(Obj(r["store"])["label"])["ar"] = "<script>";
        })), ManifestCodes.SchemaInvalid);

        AssertCode(Check(Base(r =>
        {
            Cap(r, "sms")["providers"] = new JsonArray("sms_twilio_primary", "sms_twilio_primary");
        })), ManifestCodes.SchemaInvalid);

        AssertCode(Check(Base(r =>
        {
            Obj(r["chain"])["stages"] = new JsonArray("Offered", "Teleported");
        })), ManifestCodes.SchemaInvalid);

        AssertCode(Check(Base(r =>
        {
            Arr(Obj(r["composition"])["layers"]).Add(new JsonObject
            {
                ["kind"] = "seller"
            });
        })), ManifestCodes.SchemaInvalid);
    }

    [Fact]
    public void Semantic_validation_refuses_chain_rule_violations()
    {
        AssertCode(Check(Base(r =>
        {
            Obj(r["chain"])["stages"] = new JsonArray(
                "Booked", "Confirmed", "Paid", "Shipping", "Delivered", "Reviewed");
        })), ManifestCodes.ChainStageMissingOffered);

        AssertCode(Check(Base(r =>
        {
            Obj(r["chain"])["stages"] = new JsonArray(
                "Offered", "Booked", "Confirmed", "Paid", "Shipping", "Reviewed");
        })), ManifestCodes.ChainStageOutsidePattern);

        AssertCode(Check(Base(r =>
        {
            Obj(r["chain"])["extraParties"] = new JsonArray(new JsonObject
            {
                ["key"] = "buyer",
                ["labelAr"] = "مشتري",
                ["labelEn"] = "Buyer"
            });
        })), ManifestCodes.ChainPartyKeyDuplicate);

        AssertCode(Check(Base(r =>
        {
            Obj(r["chain"])["extraParties"] = new JsonArray(
                new JsonObject { ["key"] = "partner_a", ["labelAr"] = "شريك", ["labelEn"] = "Partner" },
                new JsonObject { ["key"] = "partner_a", ["labelAr"] = "شريك", ["labelEn"] = "Partner" });
        })), ManifestCodes.ChainPartyKeyDuplicate);

        AssertCode(Check(Base(r =>
        {
            Obj(r["chain"])["operationShippingProvider"] = "shipping_express";
        })), ManifestCodes.ChainShippingProviderNotBound);

        AssertCode(Check(Base(r =>
        {
            Arr(r["capabilities"]).Add(new JsonObject
            {
                ["key"] = "shipping",
                ["providers"] = new JsonArray("shipping_standard")
            });
            Obj(r["chain"])["operationShippingProvider"] = "shipping_express";
        })), ManifestCodes.ChainShippingProviderNotBound);
    }

    [Fact]
    public void Semantic_validation_refuses_capability_and_layer_violations()
    {
        AssertCode(Check(Base(r =>
        {
            Arr(r["capabilities"]).Add(new JsonObject
            {
                ["key"] = "sms",
                ["providers"] = new JsonArray("sms_twilio_primary")
            });
        })), ManifestCodes.CapabilityDuplicate);

        AssertCode(Check(Base(r => Cap(r, "sms")["key"] = "teleport")),
            ManifestCodes.CapabilityUnknown);

        AssertCode(Check(Base(r =>
        {
            Cap(r, "sms")["providers"] = new JsonArray("ghost_provider");
        })), ManifestCodes.CapabilityProviderUnknown);

        AssertCode(Check(Base(r =>
        {
            Cap(r, "payments")["providers"] = new JsonArray("moyasar_api", "tap_payments");
        })), ManifestCodes.CapabilityCardinality);

        var nonBindable = CapabilityCatalog.All
            .SelectMany(c => c.Providers
                .Where(p => !p.IsTenantBindable)
                .Select(p => (Descriptor: c, Provider: p)))
            .First();
        AssertCode(Check(Base(r =>
        {
            r["capabilities"] = new JsonArray(new JsonObject
            {
                ["key"] = nonBindable.Descriptor.Key,
                ["providers"] = new JsonArray(nonBindable.Provider.Slug)
            });
        })), ManifestCodes.CapabilityProviderNotBindable);

        AssertCode(Check(Base(r => Obj(Layer(r)["variants"])["listing.card"] = "grid")),
            ManifestCodes.VariantValueOutOfVocabulary);

        AssertCode(Check(Base(r => Obj(Layer(r)["content"])["hero.title"] = "<b>مرحبا</b>")),
            ManifestCodes.ContentValueInvalid);

        AssertCode(Check(Base(r =>
        {
            Obj(Layer(r)["content"])["hero.ctaLabel"] = new string('a', 41);
        })), ManifestCodes.ContentTooLong);

        AssertCode(Check(Base(r =>
        {
            Arr(Obj(r["composition"])["layers"]).Add(new JsonObject { ["kind"] = "store" });
        })), ManifestCodes.LayerDuplicate);
    }

    [Fact]
    public void Semantic_document_validation_enforces_bounds_and_plain_text()
    {
        var json = Base(r =>
        {
            Obj(r["store"])["label"] = new JsonObject
            {
                ["ar"] = new string('a', 121),
                ["en"] = "<bad>"
            };
            var chain = Obj(r["chain"]);
            Obj(chain["stageActors"])["Confirmed"] = "merchant";
            chain["extraParties"] = new JsonArray(new JsonObject
            {
                ["key"] = "partner_b",
                ["labelAr"] = "",
                ["labelEn"] = ""
            });
            var layer = Layer(r);
            Obj(layer["tokens"])["color.typo"] = "#000000";
            Obj(layer["schema"])["gift_note"] = new JsonObject
            {
                ["label"] = new string('b', 81),
                ["kind"] = "text",
                ["required"] = false
            };
            Obj(layer["schema"])["color_choice"] = new JsonObject
            {
                ["label"] = "اللون",
                ["kind"] = "singleSelect",
                ["options"] = new JsonArray("أحمر", "أحمر")
            };
        });

        var result = StoreManifestValidator.ValidateDocument(Doc(json), Catalog);
        AssertCode(result, ManifestCodes.LabelTooLong);
        AssertCode(result, ManifestCodes.LabelInvalid);
        AssertCode(result, ManifestCodes.ChainActorUnknown);
        Assert.Contains(result.Violations, v =>
            v.Path == "$.chain.extraParties[0].labelAr" &&
            v.Code == ManifestCodes.LabelInvalid);
        AssertCode(result, ManifestCodes.TokenKeyOutOfVocabulary);
        AssertCode(result, ManifestCodes.SchemaLabelTooLong);
        AssertCode(result, ManifestCodes.SchemaOptionDuplicate);

        var second = Base(r =>
        {
            var schema = Obj(Layer(r)["schema"]);
            schema["color_choice"] = new JsonObject
            {
                ["label"] = "اللون",
                ["kind"] = "singleSelect"
            };
            schema["gift_note"] = new JsonObject
            {
                ["label"] = "ملاحظة",
                ["kind"] = "text",
                ["options"] = new JsonArray("خيار")
            };
            Cap(r, "sms")["providers"] =
                new JsonArray("sms_twilio_primary", "sms_twilio_primary");
        });
        var secondResult = StoreManifestValidator.ValidateDocument(Doc(second), Catalog);
        AssertCode(secondResult, ManifestCodes.SchemaOptionsRequired);
        AssertCode(secondResult, ManifestCodes.SchemaOptionsNotAllowed);
        AssertCode(secondResult, ManifestCodes.CapabilityProviderDuplicate);
    }

    [Fact]
    public void Compiler_orders_stages_and_capabilities_and_hash_is_order_independent()
    {
        var jsonA = Base(r =>
        {
            Cap(r, "sms")["providers"] = new JsonArray("sms_unifonic", "sms_twilio_primary");
        });
        var jsonB = Base(r =>
        {
            r["capabilities"] = new JsonArray(
                new JsonObject
                {
                    ["key"] = "payments",
                    ["providers"] = new JsonArray("moyasar_api")
                },
                new JsonObject
                {
                    ["key"] = "sms",
                    ["providers"] = new JsonArray("sms_twilio_primary", "sms_unifonic")
                },
                new JsonObject
                {
                    ["key"] = "notifications",
                    ["providers"] = new JsonArray("notifications_email")
                });
            Obj(r["chain"])["stages"] = new JsonArray(
                "Reviewed", "Delivered", "Shipping", "Paid", "Confirmed", "Booked", "Offered");
        });

        var validationA = Check(jsonA);
        var validationB = Check(jsonB);
        Assert.True(validationA.Ok,
            string.Join(" | ", validationA.Violations.Select(v => $"{v.Code}@{v.Path}")));
        Assert.True(validationB.Ok,
            string.Join(" | ", validationB.Violations.Select(v => $"{v.Code}@{v.Path}")));

        var compiledA = StoreManifestCompiler.Compile(validationA).Value!;
        var compiledB = StoreManifestCompiler.Compile(validationB).Value!;

        Assert.Equal(compiledA.CanonicalJson, compiledB.CanonicalJson);
        Assert.Equal(compiledA.Hash, compiledB.Hash);
        Assert.Equal(
            new[] { "Offered", "Booked", "Confirmed", "Paid", "Shipping", "Delivered", "Reviewed" },
            compiledB.Chain.Stages);
        Assert.Equal(
            new[] { "notifications", "payments", "sms" },
            compiledB.Capabilities.Select(c => c.CapabilityKey));
        Assert.Equal(
            new[] { "sms_twilio_primary", "sms_unifonic" },
            compiledB.Capabilities.Single(c => c.CapabilityKey == "sms").ProviderSlugs);
    }

    [Fact]
    public void Diff_reports_scalar_capability_chain_and_composition_changes()
    {
        var beforeValidation = Check(Base());
        var afterJson = Base(r =>
        {
            Obj(Obj(r["store"])["label"])["en"] = "Updated store";
            Cap(r, "sms")["providers"] = new JsonArray("sms_unifonic", "sms_twilio_primary");
            var chain = Obj(r["chain"]);
            chain["stages"] = new JsonArray(
                "Offered", "Booked", "Confirmed", "Paid", "Shipping", "Delivered");
            Obj(chain["stageActors"])["Offered"] = "initiator";
            var layer = Layer(r);
            Obj(layer["tokens"])["color.primary"] = "#111827";
            Obj(layer["content"])["hero.title"] = "عنوان جديد";
            Obj(layer["schema"])["delivery_note"] = new JsonObject
            {
                ["label"] = "ملاحظة التسليم",
                ["kind"] = "longText",
                ["required"] = false
            };
        });
        var afterValidation = Check(afterJson);
        Assert.True(beforeValidation.Ok);
        Assert.True(afterValidation.Ok,
            string.Join(" | ", afterValidation.Violations.Select(v => $"{v.Code}@{v.Path}")));

        var diff = StoreManifestDiff.Compare(beforeValidation.Manifest!, afterValidation.Manifest!);
        var changes = diff.Changes.ToDictionary(c => (c.Path, c.Kind), c => c);

        Assert.True(changes.ContainsKey(("store.label.en", StoreManifestDiff.Changed)));
        Assert.True(changes.ContainsKey(("capabilities.sms.providers.sms_unifonic", StoreManifestDiff.Added)));
        Assert.True(changes.ContainsKey(("chain.stages.Reviewed", StoreManifestDiff.Removed)));
        Assert.True(changes.ContainsKey(("chain.stageActors.Offered", StoreManifestDiff.Added)));
        Assert.True(changes.ContainsKey(("composition.layers.store:demo.tokens.color.primary", StoreManifestDiff.Changed)));
        Assert.True(changes.ContainsKey(("composition.layers.store:demo.content.hero.title", StoreManifestDiff.Changed)));
        Assert.True(changes.ContainsKey(("composition.layers.store:demo.schema.delivery_note", StoreManifestDiff.Added)));
        Assert.Equal("Updated store", changes[("store.label.en", StoreManifestDiff.Changed)].After);

        var empty = StoreManifestDiff.Compare(beforeValidation.Manifest!, beforeValidation.Manifest!);
        Assert.False(empty.Changed);
        Assert.Equal("no changes", empty.Summary);
    }

    [Fact]
    public void Runtime_catalog_matches_platform_catalogs_and_embedded_schema()
    {
        var catalog = Catalog;

        Assert.Equal(
            CapabilityCatalog.AllKeys.OrderBy(k => k, StringComparer.Ordinal),
            catalog.Capabilities.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var descriptor in CapabilityCatalog.All)
        {
            var rule = catalog.Capabilities[descriptor.Key];
            Assert.Equal(descriptor.Key, rule.Key);
            Assert.Equal(descriptor.ManagedCanonically, rule.ManagedCanonically);
            Assert.Equal(
                descriptor.Cardinality switch
                {
                    CapabilityCardinality.Single => StoreManifestCatalog.CardinalitySingle,
                    CapabilityCardinality.PerOperation => StoreManifestCatalog.CardinalityPerOperation,
                    _ => StoreManifestCatalog.CardinalityFanout
                },
                rule.Cardinality);
            Assert.Equal(
                descriptor.Providers.Select(p => (
                    p.Slug,
                    p.SourceCapability,
                    p.Surface == CapabilityBindingSurface.Feature ? "feature" : "tenant_provider",
                    p.IsTenantBindable,
                    string.Join(",", p.Fields.Select(f => $"{f.Code}:{f.IsRequired}")))),
                rule.Providers.Select(p => (
                    p.Slug,
                    p.SourceCapability,
                    p.Surface,
                    p.IsTenantBindable,
                    string.Join(",", p.Fields.Select(f => $"{f.Code}:{f.IsRequired}")))));
        }

        Assert.Equal(DealPatternCatalog.Actors, catalog.Actors);
        Assert.Equal(
            DealPatternCatalog.Patterns.Keys.OrderBy(k => k, StringComparer.Ordinal),
            catalog.Patterns.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (key, definition) in DealPatternCatalog.Patterns)
        {
            var rule = catalog.Patterns[key];
            Assert.Equal(definition.StageOrder.Select(s => s.ToString()), rule.Stages);
            Assert.Equal(
                DealPatternCatalog.DefaultActors.ToDictionary(
                    pair => pair.Key.ToString(), pair => pair.Value, StringComparer.Ordinal),
                rule.DefaultActors);
        }

        Assert.Equal(
            CompositionContentCatalog.All.OrderBy(p => p.Key, StringComparer.Ordinal),
            catalog.ContentSlots.OrderBy(p => p.Key, StringComparer.Ordinal));
        Assert.Equal(ThemeTokenCatalog.All.Select(t => t.Key), catalog.TokenKeys);
        Assert.Equal(
            ThemeVariantCatalog.All.Select(s => s.Key).OrderBy(k => k, StringComparer.Ordinal),
            catalog.VariantSlots.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var slot in ThemeVariantCatalog.All)
            Assert.Equal(slot.Values.Select(v => v.Value), catalog.VariantSlots[slot.Key].Values);

        var schema = StoreManifestSchema.SchemaNode;
        var defs = Obj(schema["$defs"]);
        var layer = Obj(defs["layer"]);
        var layerProperties = Obj(layer["properties"]);

        Assert.Equal(
            catalog.TokenKeys.OrderBy(k => k, StringComparer.Ordinal),
            StringsAt(layerProperties["tokens"], "propertyNames", "enum")
                .OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(
            catalog.VariantSlots.Keys.OrderBy(k => k, StringComparer.Ordinal),
            StringsAt(layerProperties["variants"], "propertyNames", "enum")
                .OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(
            catalog.ContentSlots.Keys.OrderBy(k => k, StringComparer.Ordinal),
            StringsAt(layerProperties["content"], "propertyNames", "enum")
                .OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(
            catalog.VariantSlots.Values.SelectMany(s => s.Values)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(v => v, StringComparer.Ordinal),
            StringsAt(layerProperties["variants"], "additionalProperties", "enum")
                .OrderBy(v => v, StringComparer.Ordinal));
        Assert.Equal(
            DealPatternCatalog.Patterns.Values
                .SelectMany(p => p.StageOrder.Select(s => s.ToString()))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(s => s, StringComparer.Ordinal),
            StringsAt(defs["stageName"], "enum").OrderBy(s => s, StringComparer.Ordinal));
        Assert.Equal(
            DealPatternCatalog.Actors,
            StringsAt(defs["actorName"], "enum"));
        Assert.Equal(
            DealPatternCatalog.Patterns.Keys.OrderBy(k => k, StringComparer.Ordinal),
            StringsAt(defs["chain"], "properties", "pattern", "enum")
                .OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(
            Enum.GetValues<CompositionFieldKind>().Select(k =>
                char.ToLowerInvariant(k.ToString()[0]) + k.ToString()[1..]).OrderBy(k => k, StringComparer.Ordinal),
            StringsAt(defs["fieldSpec"], "properties", "kind", "enum")
                .OrderBy(k => k, StringComparer.Ordinal));
    }

    [Fact]
    public void Runtime_preview_is_in_memory_and_refuses_store_mismatch()
    {
        var (world, runtime) = BuildRuntime();
        var preview = runtime.Preview("demo", Base(), sellerId: Guid.NewGuid());

        Assert.True(preview.Ok, preview.Message);
        Assert.NotNull(preview.Compiled);
        Assert.NotNull(preview.Storefront);
        Assert.Equal("demo", preview.Storefront!.StoreSlug);
        Assert.Empty(world.Stored);
        Assert.Equal(0, world.SaveCalls);
        Assert.Empty(world.Touches);

        var mismatch = runtime.Preview("other", Base());
        Assert.False(mismatch.Ok);
        Assert.Equal(StoreManifestRuntimeCodes.StoreMismatch, mismatch.Refusal);
        Assert.Contains(mismatch.Violations,
            v => v.Code == StoreManifestRuntimeCodes.StoreMismatch);
        Assert.Empty(world.Stored);

        var badSlug = runtime.Preview("not a slug", Base());
        Assert.False(badSlug.Ok);
        Assert.Equal(ManifestCodes.StoreSlugInvalid, badSlug.Refusal);
    }

    [Fact]
    public async Task Runtime_publish_applies_capabilities_chain_and_composition()
    {
        var (world, runtime) = BuildRuntime();
        var at = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var result = await runtime.PublishAsync("demo", Base(), "tester", at, "first");
        Assert.True(result.Ok, result.Message + " " + result.Refusal);
        Assert.Null(result.Refusal);
        var compiled = result.Compiled!;
        var revision = result.Revision!;

        Assert.Equal(CompositionRevisionStatuses.Published, revision.Status);
        Assert.Equal(compiled.Hash, revision.ManifestHash);
        Assert.Equal(compiled.CanonicalJson, revision.ManifestJson);
        Assert.Single(revision.Layers);
        Assert.Equal("#0f766e", revision.Layers[0].Tokens["color.primary"]);

        var featureDoc = world.Read<FeatureConfigDocument>(FeatureConfigDocument.DocumentId)!;
        Assert.Equal(
            FeatureBindingStatuses.Active,
            featureDoc.Entries[FeatureConfigDocument.EntryKey("notifications", "notifications_email")].Status);
        Assert.Equal(
            FeatureBindingStatuses.Pending,
            featureDoc.Entries[FeatureConfigDocument.EntryKey("sms", "sms_twilio_primary")].Status);

        var chain = world.Read<DealChainConfigDocument>(DealChainConfigDocument.DocumentId)!;
        Assert.Equal("marketplace", chain.Pattern);
        Assert.Equal(
            new[] { "Offered", "Booked", "Confirmed", "Paid", "Shipping", "Delivered", "Reviewed" },
            chain.Stages);
        Assert.Equal("counterparty", chain.StageActors["Confirmed"]);
        Assert.Single(chain.ExtraParties);
        Assert.Equal("partner_a", chain.ExtraParties[0].Key);
        Assert.Null(chain.OperationShippingProvider);
        Assert.Equal("tester", chain.UpdatedBy);

        var unified = world.Read<CapabilityBindingDocument>(CapabilityBindingDocument.DocumentId)!;
        Assert.Equal(
            CapabilityBindingStatuses.Active,
            unified.FindFeature("notifications", "notifications_email")!.Status);
        Assert.Equal(
            CapabilityBindingStatuses.Pending,
            unified.FindFeature("sms", "sms_twilio_primary")!.Status);
        var payment = unified.FindProvider("payments")!;
        Assert.Equal("moyasar_api", payment.ProviderSlug);
        Assert.Equal(CapabilityBindingStatuses.Pending, payment.Status);
        Assert.Null(world.Read<TenantProviderBinding>("payments"));

        var head = await runtime.CurrentHeadAsync("demo");
        Assert.NotNull(head);
        Assert.Equal(revision.Id, head!.RevisionId);
        Assert.Equal(compiled.Hash, head.ManifestHash);
        Assert.Equal(compiled.CanonicalJson, head.ManifestJson);
        Assert.Equal(compiled.CanonicalJson, await runtime.CurrentManifestJsonAsync("demo"));
    }

    [Fact]
    public async Task Runtime_chain_preflight_requires_an_active_shipping_provider()
    {
        string ShippingManifest() => Base(r =>
        {
            Arr(r["capabilities"]).Add(new JsonObject
            {
                ["key"] = "shipping",
                ["providers"] = new JsonArray("shipping_standard")
            });
            Obj(r["chain"])["operationShippingProvider"] = "shipping_standard";
        });

        var (world, runtime) = BuildRuntime();
        var refused = await runtime.PublishAsync("demo", ShippingManifest(), "tester");
        Assert.False(refused.Ok);
        Assert.Equal(DealChainRefusals.ShippingProviderNotBound, refused.Refusal);
        Assert.Empty(world.Stored);
        Assert.Equal(0, world.SaveCalls);

        var (world2, runtime2) = BuildRuntime();
        world2.Put(new FeatureConfigDocument
        {
            Id = FeatureConfigDocument.DocumentId,
            TenantSlug = "demo",
            Entries = new Dictionary<string, FeatureBindingEntry>(StringComparer.Ordinal)
            {
                [FeatureConfigDocument.EntryKey("shipping", "shipping_standard")] = new()
                {
                    FeatureKey = "shipping",
                    ProviderSlug = "shipping_standard",
                    Status = FeatureBindingStatuses.Active,
                    BoundBy = "seed",
                    BoundAt = DateTime.UtcNow
                }
            }
        });

        var published = await runtime2.PublishAsync("demo", ShippingManifest(), "tester");
        Assert.True(published.Ok, published.Message + " " + published.Refusal);
        var chain = world2.Read<DealChainConfigDocument>(DealChainConfigDocument.DocumentId)!;
        Assert.Equal("shipping_standard", chain.OperationShippingProvider);
        var features = world2.Read<FeatureConfigDocument>(FeatureConfigDocument.DocumentId)!;
        Assert.Equal(
            FeatureBindingStatuses.Active,
            features.Entries[FeatureConfigDocument.EntryKey("shipping", "shipping_standard")].Status);
    }

    [Fact]
    public async Task Runtime_provider_switch_preserves_and_rolls_back_full_manifest()
    {
        var (world, runtime) = BuildRuntime();
        var at = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        world.Put(new TenantProviderBinding
        {
            Id = "payments",
            Slug = "payments",
            TenantSlug = "demo",
            ProviderSlug = "moyasar_api",
            Status = TenantProviderBinding.StatusActive,
            Values = new Dictionary<string, StoredValue>(StringComparer.Ordinal)
            {
                ["secret_key"] = new StoredValue
                {
                    Kind = CredentialKinds.SecretKey,
                    Cipher = "cipher",
                    Nonce = "nonce",
                    Tag = "tag",
                    Aad = "aad"
                }
            },
            BoundBy = "seed",
            BoundAt = at
        });

        var first = await runtime.PublishAsync("demo", Base(), "tester", at, "first");
        Assert.True(first.Ok, first.Message + " " + first.Refusal);

        var unified = world.Read<CapabilityBindingDocument>(CapabilityBindingDocument.DocumentId)!;
        Assert.Equal("moyasar_api", unified.FindProvider("payments")!.ProviderSlug);
        Assert.Equal(CapabilityBindingStatuses.Active, unified.FindProvider("payments")!.Status);
        var legacy = world.Read<TenantProviderBinding>("payments")!;
        Assert.Equal(TenantProviderBinding.StatusActive, legacy.Status);
        Assert.Equal("cipher", legacy.Values["secret_key"].Cipher);

        var secondJson = Base(r =>
        {
            Cap(r, "payments")["providers"] = new JsonArray("tap_payments");
            var chain = Obj(r["chain"]);
            chain["stages"] = new JsonArray("Offered", "Booked", "Confirmed", "Paid", "Delivered");
            chain["stageActors"] = new JsonObject
            {
                ["Confirmed"] = "counterparty",
                ["Delivered"] = "either"
            };
            Obj(Layer(r)["content"])["hero.title"] = "مرحبا بالعودة";
        });
        var second = await runtime.PublishAsync("demo", secondJson, "tester", at.AddHours(1), "second");
        Assert.True(second.Ok, second.Message + " " + second.Refusal);
        Assert.NotEqual(first.Compiled!.Hash, second.Compiled!.Hash);

        var unified2 = world.Read<CapabilityBindingDocument>(CapabilityBindingDocument.DocumentId)!;
        var payment2 = unified2.FindProvider("payments")!;
        Assert.Equal("tap_payments", payment2.ProviderSlug);
        Assert.Equal(CapabilityBindingStatuses.Pending, payment2.Status);
        var legacy2 = world.Read<TenantProviderBinding>("payments")!;
        Assert.Equal(TenantProviderBinding.StatusRevoked, legacy2.Status);
        Assert.Contains("secret_key", legacy2.Values.Keys);

        var chain2 = world.Read<DealChainConfigDocument>(DealChainConfigDocument.DocumentId)!;
        Assert.DoesNotContain("Shipping", chain2.Stages);
        Assert.Equal(5, chain2.Stages.Count);

        var diffSame = await runtime.DiffAsync("demo", secondJson);
        Assert.True(diffSame.Ok, diffSame.Message + " " + diffSame.Refusal);
        Assert.False(diffSame.Diff!.Changed);

        var diffBack = await runtime.DiffAsync("demo", Base());
        Assert.True(diffBack.Ok, diffBack.Message + " " + diffBack.Refusal);
        Assert.Contains(diffBack.Diff!.Changes,
            c => c.Path == "chain.stages.Shipping" && c.Kind == StoreManifestDiff.Added);
        Assert.Contains(diffBack.Diff.Changes,
            c => c.Path == "capabilities.payments.providers.moyasar_api" &&
                 c.Kind == StoreManifestDiff.Added);
        Assert.Contains(diffBack.Diff.Changes,
            c => c.Path == "capabilities.payments.providers.tap_payments" &&
                 c.Kind == StoreManifestDiff.Removed);
        Assert.Contains(diffBack.Diff.Changes,
            c => c.Path == "composition.layers.store:demo.content.hero.title" &&
                 c.Kind == StoreManifestDiff.Changed);

        var rolled = await runtime.RollbackAsync(
            "demo", first.Revision!.Id, "tester", at.AddHours(2), "rollback");
        Assert.True(rolled.Ok, rolled.Message + " " + rolled.Refusal);
        var rev3 = rolled.Revision!;
        Assert.Equal(CompositionRevisionStatuses.Published, rev3.Status);
        Assert.Equal(first.Revision.Id, rev3.RolledBackFromRevisionId);
        Assert.Equal(first.Compiled.Hash, rev3.ManifestHash);
        Assert.Equal(first.Compiled.CanonicalJson, rev3.ManifestJson);
        Assert.Equal("مرحبا بكم", rev3.Layers[0].Content["hero.title"]);

        var head = await runtime.CurrentHeadAsync("demo");
        Assert.NotNull(head);
        Assert.Equal(rev3.Id, head!.RevisionId);
        Assert.Equal(first.Compiled.Hash, head.ManifestHash);

        var unified3 = world.Read<CapabilityBindingDocument>(CapabilityBindingDocument.DocumentId)!;
        var payment3 = unified3.FindProvider("payments")!;
        Assert.Equal("moyasar_api", payment3.ProviderSlug);
        Assert.Equal(CapabilityBindingStatuses.Active, payment3.Status);
        var legacy3 = world.Read<TenantProviderBinding>("payments")!;
        Assert.Equal(TenantProviderBinding.StatusActive, legacy3.Status);
        Assert.Equal("moyasar_api", legacy3.ProviderSlug);

        var chain3 = world.Read<DealChainConfigDocument>(DealChainConfigDocument.DocumentId)!;
        Assert.Contains("Shipping", chain3.Stages);
        Assert.Equal(7, chain3.Stages.Count);
        Assert.Null(chain3.OperationShippingProvider);
    }

    [Fact]
    public async Task Runtime_diff_without_head_and_rollback_unknown_revision_are_refused()
    {
        var (world, runtime) = BuildRuntime();

        Assert.Null(await runtime.CurrentHeadAsync("demo"));
        var missing = await runtime.DiffAsync("demo", Base());
        Assert.False(missing.Ok);
        Assert.Equal(StoreManifestRuntimeCodes.CurrentMissing, missing.Refusal);
        Assert.Empty(world.Stored);

        var rollback = await runtime.RollbackAsync("demo", "rev-404", "tester");
        Assert.False(rollback.Ok);
        Assert.Equal(CompositionCodes.RevisionNotFound, rollback.Refusal);
        Assert.Empty(world.Stored);
    }

    [Fact]
    public void Manifest_contract_library_is_pure_and_embeds_schema()
    {
        var projectPath = Path.Combine(
            ThemeZeroEquivalenceTests.RepoRoot,
            "libs/core/ACommerce.Platform.Manifests/ACommerce.Platform.Manifests.csproj");
        var project = XDocument.Load(projectPath);

        Assert.Empty(project.Descendants("ProjectReference"));
        Assert.Empty(project.Descendants("FrameworkReference"));
        Assert.Equal(
            new[] { "JsonSchema.Net" },
            project.Descendants("PackageReference")
                .Select(e => (string?)e.Attribute("Include"))
                .Where(v => v is not null)
                .Select(v => v!)
                .ToArray());
        Assert.Contains(
            project.Descendants("EmbeddedResource")
                .Select(e => (string?)e.Attribute("Include")),
            resource => resource is not null &&
                        resource.EndsWith("store-manifest.v1.schema.json", StringComparison.Ordinal));

        var schema = StoreManifestSchema.SchemaNode;
        Assert.Equal(StoreManifestSchema.SchemaId, schema["$id"]!.GetValue<string>());
        Assert.Equal(StoreManifestSchema.CurrentVersion,
            schema["properties"]!["schemaVersion"]!["const"]!.GetValue<int>());
    }
}
