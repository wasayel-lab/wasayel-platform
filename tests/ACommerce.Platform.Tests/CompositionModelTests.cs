using ACommerce.Kit.Theme;
using ACommerce.Templates.Customer.Marketplace.Services.Composition;
using Xunit;

namespace ACommerce.Platform.Tests;

public class CompositionModelTests
{
    private const string Slug = "flower-shop";
    private static readonly Guid SellerA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SellerB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTime T0 = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

    private static CompositionLayer StoreLayer() => new()
    {
        Ref = CompositionLayerRef.StoreLayer(Slug),
        Tokens = new() { ["color.primary"] = "#112233" },
        Variants = new() { ["header.bar"] = "compact" },
        Content = new()
        {
            ["hero.title"] = "Store hero",
            ["store.description"] = "Store description"
        },
        Schema = new()
        {
            ["material"] = new CompositionFieldSpec("material", "Material", CompositionFieldKind.Text)
        }
    };

    private static CompositionLayer SellerLayer(Guid sellerId) => new()
    {
        Ref = CompositionLayerRef.SellerLayer(Slug, sellerId),
        Tokens = new() { ["color.primary"] = "#223344" },
        Content = new() { ["hero.title"] = "Seller hero" },
        Schema = new()
        {
            ["size"] = new CompositionFieldSpec(
                "size", "Size", CompositionFieldKind.SingleSelect, true,
                new[] { "S", "M", "L" })
        }
    };

    private static CompositionLayer ProductLayer(Guid? sellerId = null) => new()
    {
        Ref = CompositionLayerRef.ProductLayer(Slug, "prod-1", sellerId),
        Tokens = new() { ["color.primary"] = "#334455" },
        Content = new() { ["hero.title"] = "Product hero" },
        Schema = new()
        {
            ["size"] = new CompositionFieldSpec(
                "size", "Product size", CompositionFieldKind.SingleSelect, false,
                new[] { "XL", "XXL" })
        }
    };

    // ─── المراجع والطبقات ─────────────────────────────────────────────────

    [Fact]
    public void LayerRefs_ValidateAndOrderAndKey()
    {
        var platform = CompositionLayerRef.Platform;
        var store = CompositionLayerRef.StoreLayer("  FLOWER-SHOP ");
        var seller = CompositionLayerRef.SellerLayer(Slug, SellerA);
        var product = CompositionLayerRef.ProductLayer(Slug, "PROD-1", SellerA);

        Assert.True(platform.IsValid);
        Assert.True(store.IsValid);
        Assert.True(seller.IsValid);
        Assert.True(product.IsValid);
        Assert.Equal("platform", platform.Key);
        Assert.Equal("store:flower-shop", store.Key);
        Assert.Equal($"store:flower-shop/seller:{SellerA:D}", seller.Key);
        Assert.Equal($"store:flower-shop/seller:{SellerA:D}/product:prod-1", product.Key);
        Assert.True(platform.Rank < store.Rank);
        Assert.True(store.Rank < seller.Rank);
        Assert.True(seller.Rank < product.Rank);
    }

    [Fact]
    public void LayerRefs_OutOfScope_AreInvalid()
    {
        Assert.False(new CompositionLayerRef(CompositionLayerKind.Store, "").IsValid);
        Assert.False(new CompositionLayerRef(CompositionLayerKind.Store, "BAD SLUG").IsValid);
        Assert.False(new CompositionLayerRef(CompositionLayerKind.Store, Slug, SellerA).IsValid);
        Assert.False(new CompositionLayerRef(CompositionLayerKind.Seller, Slug, Guid.Empty).IsValid);
        Assert.False(new CompositionLayerRef(CompositionLayerKind.Product, Slug, null, "").IsValid);
        Assert.False(new CompositionLayerRef((CompositionLayerKind)99, Slug).IsValid);
        Assert.False(CompositionScopeRules.IsValidForStore(CompositionLayerRef.Platform, Slug));
        Assert.False(CompositionScopeRules.IsValidForStore(
            CompositionLayerRef.StoreLayer("other-shop"), Slug));
    }

    // ─── تركيب الطبقات والأسبقية ──────────────────────────────────────────

    [Fact]
    public void EmptyComposition_ReturnsPlatformDefault_ByReference()
    {
        var result = CompositionEngine.Resolve(Array.Empty<CompositionLayer>(), Slug);

        Assert.True(result.Ok);
        Assert.NotNull(result.Value);
        Assert.Same(ThemeCatalog.Default, result.Value!.Theme);
        Assert.Equal(ThemeCatalog.Default.Css, result.Value.Css);
        Assert.Empty(result.Value.Content);
        Assert.Empty(result.Value.Schema);
        Assert.Empty(result.Value.AppliedLayerKeys);
        Assert.Null(result.Value.RevisionId);
    }

    [Fact]
    public void Resolve_AppliesStoreThenSellerThenProductOverrides()
    {
        var layers = new[] { StoreLayer(), SellerLayer(SellerA), ProductLayer(SellerA) };

        var storeOnly = CompositionEngine.Resolve(layers, Slug, revisionId: "rev-1");
        Assert.True(storeOnly.Ok);
        var s = storeOnly.Value!;
        Assert.Equal("#112233", s.Theme["color.primary"]);
        Assert.Contains("--wsl-color-primary:#112233;", s.Css);
        Assert.Equal("compact", s.Theme.VariantValue("header.bar"));
        Assert.Equal("Store hero", s.Content["hero.title"]);
        Assert.Equal("Material", s.Schema["material"].Label);
        Assert.False(s.Schema.ContainsKey("size"));
        Assert.Equal("rev-1", s.RevisionId);
        Assert.Equal(new[] { "store:flower-shop" }, s.AppliedLayerKeys);

        var sellerOnly = CompositionEngine.Resolve(layers, Slug, SellerA);
        Assert.True(sellerOnly.Ok);
        var se = sellerOnly.Value!;
        Assert.Equal("#223344", se.Theme["color.primary"]);
        Assert.Equal("Seller hero", se.Content["hero.title"]);
        Assert.Equal("Store description", se.Content["store.description"]);
        Assert.True(se.Schema.ContainsKey("material"));
        Assert.Equal("Size", se.Schema["size"].Label);
        Assert.Equal("Store hero", CompositionEngine
            .Resolve(layers, Slug, SellerB).Value!.Content["hero.title"]);

        var withProduct = CompositionEngine.Resolve(layers, Slug, SellerA, "prod-1");
        Assert.True(withProduct.Ok);
        var p = withProduct.Value!;
        Assert.Equal("#334455", p.Theme["color.primary"]);
        Assert.Equal("Product hero", p.Content["hero.title"]);
        Assert.Equal("Product size", p.Schema["size"].Label);
        Assert.Equal(new[] { "XL", "XXL" }, p.Schema["size"].Options);
        Assert.Equal(new[]
        {
            "store:flower-shop",
            $"store:flower-shop/seller:{SellerA:D}",
            $"store:flower-shop/seller:{SellerA:D}/product:prod-1"
        }, p.AppliedLayerKeys);

        var otherSellerProduct = CompositionEngine.Resolve(
            layers, Slug, SellerB, "prod-1");
        Assert.True(otherSellerProduct.Ok);
        Assert.Equal("#112233", otherSellerProduct.Value!.Theme["color.primary"]);
        Assert.Equal("Store hero", otherSellerProduct.Value.Content["hero.title"]);
    }

    [Fact]
    public void ProductLayerWithoutSeller_AppliesToAnySellerContext()
    {
        var product = ProductLayer();
        var result = CompositionEngine.Resolve(
            new[] { SellerLayer(SellerA), product }, Slug, SellerA, "prod-1");

        Assert.True(result.Ok);
        Assert.Equal("#334455", result.Value!.Theme["color.primary"]);
        Assert.Equal("Product hero", result.Value.Content["hero.title"]);
    }

    [Fact]
    public void Compose_RejectsContrastBelowAa()
    {
        var layer = new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Tokens = new()
            {
                ["color.bg"] = "#FFFFFF",
                ["color.text"] = "#FFFFFF"
            }
        };

        var result = CompositionEngine.Resolve(new[] { layer }, Slug);

        Assert.False(result.Ok);
        Assert.Contains(result.Violations, v => v.Code == ThemeContrastRule.ViolationCode);
    }

    // ─── المعاجم المغلقة: الرموز والمتغيّرات ────────────────────────────────

    [Fact]
    public void ThemeLayer_ClosedTokenVocabulary_IsEnforced()
    {
        var unknownKey = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Tokens = new() { ["color.unknown"] = "#112233" }
        });
        Assert.Contains(unknownKey, v => v.Code == "token_key_out_of_vocabulary");

        var cssInjection = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Tokens = new() { ["color.primary"] = "#112233; color: red" }
        });
        Assert.Contains(cssInjection, v => v.Code == "value_unsafe_characters");

        var badValue = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Tokens = new() { ["color.primary"] = "not-a-color" }
        });
        Assert.Contains(badValue, v => v.Code == "color_malformed");
    }

    [Fact]
    public void ThemeLayer_ClosedVariantVocabulary_IsEnforced()
    {
        var valid = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Variants = new() { ["listing.card"] = "compact" }
        });
        Assert.Empty(valid);

        var unknownSlot = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Variants = new() { ["layout.magic"] = "compact" }
        });
        Assert.Contains(unknownSlot, v => v.Code == "variant_slot_out_of_vocabulary");

        var unknownValue = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Variants = new() { ["listing.card"] = "floating" }
        });
        Assert.Contains(unknownValue, v => v.Code == "variant_value_out_of_vocabulary");
    }

    // ─── المعجم المغلق: المحتوى ────────────────────────────────────────────

    [Fact]
    public void Content_ClosedVocabulary_IsEnforced()
    {
        var unknown = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Content = new() { ["hero.customHtml"] = "anything" }
        });
        Assert.Contains(unknown, v => v.Code == CompositionCodes.ContentKeyOutOfVocabulary);

        var html = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Content = new() { ["hero.title"] = "<script>alert(1)</script>" }
        });
        Assert.Contains(html, v => v.Code == CompositionCodes.ContentValueInvalid);

        var js = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Content = new() { ["hero.ctaLabel"] = "javascript:alert(1)" }
        });
        Assert.Contains(js, v => v.Code == CompositionCodes.ContentValueInvalid);

        var tooLong = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Content = new() { ["hero.title"] = new string('a', 121) }
        });
        Assert.Contains(tooLong, v => v.Code == CompositionCodes.ContentTooLong);

        var empty = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Content = new() { ["hero.title"] = "   " }
        });
        Assert.Contains(empty, v => v.Code == CompositionCodes.ContentValueInvalid);
    }

    // ─── المعجم المغلق: المخطط ────────────────────────────────────────────

    [Fact]
    public void Schema_ClosedVocabulary_IsEnforced()
    {
        var valid = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Schema = new()
            {
                ["material"] = new CompositionFieldSpec(
                    "material", "Material", CompositionFieldKind.SingleSelect,
                    false, new[] { "Cotton", "Wool" })
            }
        });
        Assert.Empty(valid);

        var badKey = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Schema = new()
            {
                ["Bad-Key"] = new CompositionFieldSpec(
                    "Bad-Key", "Label", CompositionFieldKind.Text)
            }
        });
        Assert.Contains(badKey, v => v.Code == CompositionCodes.SchemaKeyInvalid);

        var badKind = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Schema = new()
            {
                ["material"] = new CompositionFieldSpec(
                    "material", "Material", (CompositionFieldKind)99)
            }
        });
        Assert.Contains(badKind, v => v.Code == CompositionCodes.SchemaKindOutOfVocabulary);

        var badLabel = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Schema = new()
            {
                ["material"] = new CompositionFieldSpec(
                    "material", "<b>Material</b>", CompositionFieldKind.Text)
            }
        });
        Assert.Contains(badLabel, v => v.Code == CompositionCodes.SchemaLabelInvalid);

        var missingOptions = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Schema = new()
            {
                ["size"] = new CompositionFieldSpec(
                    "size", "Size", CompositionFieldKind.SingleSelect)
            }
        });
        Assert.Contains(missingOptions, v => v.Code == CompositionCodes.SchemaOptionsRequired);

        var optionsNotAllowed = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Schema = new()
            {
                ["note"] = new CompositionFieldSpec(
                    "note", "Note", CompositionFieldKind.Text,
                    false, new[] { "x" })
            }
        });
        Assert.Contains(optionsNotAllowed, v => v.Code == CompositionCodes.SchemaOptionsNotAllowed);

        var duplicateOption = CompositionLayerValidator.ValidateLayer(new CompositionLayer
        {
            Ref = CompositionLayerRef.StoreLayer(Slug),
            Schema = new()
            {
                ["size"] = new CompositionFieldSpec(
                    "size", "Size", CompositionFieldKind.MultiSelect,
                    false, new[] { "S", "s" })
            }
        });
        Assert.Contains(duplicateOption, v => v.Code == CompositionCodes.SchemaOptionDuplicate);
    }

    // ─── المراجعات: مسودة، معاينة، نشر، تراجع ──────────────────────────────

    [Fact]
    public void Revision_Lifecycle_PreviewPublishAndRollback()
    {
        var ledger = CompositionRevisions.NewLedger(Slug);

        var v1 = CompositionRevisions.CreateDraft(
            ledger, new[] { StoreLayer() }, "owner", T0, "first");
        Assert.True(v1.Ok);
        Assert.Equal("rev-1", v1.Revision!.Id);
        Assert.True(v1.Revision.IsDraft);
        Assert.Equal(2, ledger.NextNumber);

        var published1 = CompositionRevisions.Publish(ledger, "rev-1", "owner", T0.AddMinutes(1));
        Assert.True(published1.Ok);
        Assert.True(published1.Revision!.IsPublished);
        Assert.Equal("rev-1", ledger.HeadRevisionId);

        var v2 = CompositionRevisions.CreateDraft(
            ledger,
            new[]
            {
                new CompositionLayer
                {
                    Ref = CompositionLayerRef.StoreLayer(Slug),
                    Content = new() { ["hero.title"] = "Version two" }
                }
            },
            "owner",
            T0.AddMinutes(2));
        Assert.True(v2.Ok);
        Assert.Equal("rev-2", v2.Revision!.Id);
        Assert.Equal(3, ledger.NextNumber);

        var preview = CompositionRevisions.Preview(ledger, "rev-2");
        Assert.True(preview.Ok);
        Assert.Equal("Version two", preview.Value!.Content["hero.title"]);
        Assert.Equal("rev-2", preview.Value.RevisionId);
        Assert.Equal("rev-1", ledger.HeadRevisionId);
        Assert.Equal("Store hero", CompositionRevisions
            .ResolvePublished(ledger).Value!.Content["hero.title"]);

        var published2 = CompositionRevisions.Publish(ledger, "rev-2", "owner", T0.AddMinutes(3));
        Assert.True(published2.Ok);
        Assert.Equal(CompositionRevisionStatuses.Superseded, ledger.FindRevision("rev-1")!.Status);
        Assert.Equal("rev-2", ledger.HeadRevisionId);

        var updated = CompositionRevisions.UpdateDraft(
            ledger, "rev-2", new[] { StoreLayer() });
        Assert.False(updated.Ok);
        Assert.Equal(CompositionCodes.RevisionNotDraft, updated.Refusal);

        var rollback = CompositionRevisions.Rollback(
            ledger, "rev-1", "owner", T0.AddMinutes(4), "undo");
        Assert.True(rollback.Ok);
        Assert.Equal("rev-3", rollback.Revision!.Id);
        Assert.Equal("rev-1", rollback.Revision.RolledBackFromRevisionId);
        Assert.True(rollback.Revision.IsPublished);
        Assert.Equal(CompositionRevisionStatuses.Superseded, ledger.FindRevision("rev-2")!.Status);
        Assert.Equal("rev-3", ledger.HeadRevisionId);
        Assert.Equal(4, ledger.NextNumber);
        Assert.Equal(3, ledger.Revisions.Count);
        Assert.Equal("Store hero", CompositionRevisions
            .ResolvePublished(ledger).Value!.Content["hero.title"]);
    }

    [Fact]
    public void Revision_RefusesWrongTransitionsAndUnknownRevisions()
    {
        var ledger = CompositionRevisions.NewLedger(Slug);

        var draft = CompositionRevisions.CreateDraft(
            ledger, new[] { StoreLayer() }, "owner", T0);
        Assert.True(draft.Ok);

        Assert.Equal(CompositionCodes.RevisionNotFound,
            CompositionRevisions.Publish(ledger, "missing", "owner", T0).Refusal);
        Assert.Equal(CompositionCodes.RevisionNotRollbackTarget,
            CompositionRevisions.Rollback(ledger, "rev-1", "owner", T0).Refusal);
        Assert.Equal(CompositionCodes.RevisionNotFound,
            CompositionRevisions.Preview(ledger, "missing").Refusal);
        Assert.Equal(CompositionCodes.RevisionNotFound,
            CompositionRevisions.UpdateDraft(ledger, "missing", new[] { StoreLayer() }).Refusal);

        var edit = CompositionRevisions.UpdateDraft(
            ledger,
            "rev-1",
            new[]
            {
                new CompositionLayer
                {
                    Ref = CompositionLayerRef.StoreLayer(Slug),
                    Content = new() { ["hero.title"] = "Edited" }
                }
            },
            "edited");
        Assert.True(edit.Ok);
        Assert.Equal("Edited", CompositionRevisions.Preview(ledger, "rev-1").Value!.Content["hero.title"]);

        Assert.True(CompositionRevisions.Publish(ledger, "rev-1", "owner", T0).Ok);
        Assert.Equal(CompositionCodes.RevisionNotDraft,
            CompositionRevisions.Publish(ledger, "rev-1", "owner", T0).Refusal);
        Assert.Equal(CompositionCodes.RevisionNotDraft,
            CompositionRevisions.UpdateDraft(ledger, "rev-1", new[] { StoreLayer() }).Refusal);
    }

    [Fact]
    public void Revision_DraftValidation_RejectsPlatformWrongStoreAndDuplicates()
    {
        var ledger = CompositionRevisions.NewLedger(Slug);

        var platformLayer = CompositionRevisions.CreateDraft(
            ledger,
            new[]
            {
                new CompositionLayer
                {
                    Ref = CompositionLayerRef.Platform,
                    Tokens = new() { ["color.primary"] = "#112233" }
                }
            },
            "owner", T0);
        Assert.False(platformLayer.Ok);
        Assert.Equal(CompositionCodes.RevisionInvalid, platformLayer.Refusal);
        Assert.Contains(platformLayer.Violations, v => v.Code == CompositionCodes.LayerNotAllowed);

        var wrongStore = CompositionRevisions.CreateDraft(
            ledger,
            new[]
            {
                new CompositionLayer
                {
                    Ref = CompositionLayerRef.StoreLayer("other-shop"),
                    Content = new() { ["hero.title"] = "Wrong" }
                }
            },
            "owner", T0);
        Assert.False(wrongStore.Ok);
        Assert.Contains(wrongStore.Violations, v => v.Code == CompositionCodes.LayerScopeMismatch);

        var duplicate = CompositionRevisions.CreateDraft(
            ledger,
            new[]
            {
                new CompositionLayer
                {
                    Ref = CompositionLayerRef.StoreLayer(Slug),
                    Content = new() { ["hero.title"] = "One" }
                },
                new CompositionLayer
                {
                    Ref = CompositionLayerRef.StoreLayer(Slug),
                    Content = new() { ["hero.title"] = "Two" }
                }
            },
            "owner", T0);
        Assert.False(duplicate.Ok);
        Assert.Contains(duplicate.Violations, v => v.Code == CompositionCodes.LayerDuplicate);
        Assert.Empty(ledger.Revisions);
        Assert.Equal(1, ledger.NextNumber);
    }

    [Fact]
    public void Revision_Publish_RejectsInvalidCompositionWithoutMutatingLedger()
    {
        var ledger = CompositionRevisions.NewLedger(Slug);
        var draft = CompositionRevisions.CreateDraft(
            ledger,
            new[]
            {
                new CompositionLayer
                {
                    Ref = CompositionLayerRef.StoreLayer(Slug),
                    Tokens = new()
                    {
                        ["color.bg"] = "#FFFFFF",
                        ["color.text"] = "#FFFFFF"
                    }
                }
            },
            "owner", T0);
        Assert.True(draft.Ok);

        var publish = CompositionRevisions.Publish(ledger, "rev-1", "owner", T0);

        Assert.False(publish.Ok);
        Assert.Equal(CompositionCodes.PublishRefused, publish.Refusal);
        Assert.Contains(publish.Violations, v => v.Code == ThemeContrastRule.ViolationCode);
        Assert.Null(ledger.HeadRevisionId);
        Assert.True(ledger.FindRevision("rev-1")!.IsDraft);
    }

    [Fact]
    public void Revision_NewLedger_InvalidStoreSlugIsRefused()
    {
        var ledger = CompositionRevisions.NewLedger(Slug);
        var bad = CompositionRevisions.CreateDraft(
            ledger, new[] { StoreLayer() }, "owner", T0);
        Assert.True(bad.Ok);

        var invalid = CompositionRevisions.NewLedger("bad slug!");
        var result = CompositionRevisions.CreateDraft(invalid, new[] { StoreLayer() }, "owner", T0);
        Assert.False(result.Ok);
        Assert.Equal(CompositionCodes.RevisionInvalid, result.Refusal);
        Assert.Contains(result.Violations, v => v.Code == CompositionCodes.StoreInvalid);
    }

    [Fact]
    public void Revisions_AreClonedFromCallerLayers()
    {
        var ledger = CompositionRevisions.NewLedger(Slug);
        var layer = StoreLayer();
        var draft = CompositionRevisions.CreateDraft(ledger, new[] { layer }, "owner", T0);
        Assert.True(draft.Ok);

        layer.Content["hero.title"] = "Mutated after create";
        layer.Tokens["color.primary"] = "#000000";

        var preview = CompositionRevisions.Preview(ledger, "rev-1");
        Assert.Equal("Store hero", preview.Value!.Content["hero.title"]);
        Assert.Equal("#112233", preview.Value.Theme["color.primary"]);
    }
}
