# ADR-052 — Multi-scope modular monolith for Wasayel and every store inside it

- Status: accepted
- Date: 2026-12-24
- Supersedes: none
- Scope: provider capabilities, bindings, store composition, deal flows, agents, read models

## Context

Wasayel is a multi-tenant SaaS that builds multi-vendor marketplaces. Each store runs the same
building blocks as the mother platform — authentication, chat, notifications, complaints, profile,
payments, shipping, deal flows, analytics, marketing and accounting — with different third-party
providers and smaller quotas. Sellers inside a store need a subset of the same powers: partial
brand/theme changes, product attribute customisation, and an AI agent that performs those edits.

Today those building blocks exist, but they are assembled in four parallel ways:

1. `ProviderCatalog` describes platform/vendor provider definitions in embedded JSON.
2. `FeatureCatalog` describes tenant-configurable features (shipping, SMS, email, notifications).
3. `TenantProviderService` stores one active payment/definition binding per capability, while
   `TenantFeatureService` stores many feature bindings in a second document.
4. `FeatureDispatchService`, `FeatureShippingService`, `DealsService` and `AgentService` each
   contain their own routing, identity and policy logic.

Adding a capability, provider, seller-level feature or scoped agent therefore touches several
switches and documents. The goal is a single vocabulary and one composition path without breaking
current routes, documents, keys or pinned behavior.

## Decision

Adopt a **multi-scope modular monolith** with a unified capability model:

- **One capability vocabulary.** `CapabilityDescriptor`/`CapabilityCatalog` unify catalogue data
  from `FeatureCatalog` and `ProviderCatalog`. Legacy catalogues remain as compatibility views.
- **One dispatch seam.** `ICapabilityHandler` and `CapabilityDispatcher` route an operation to a
  provider adapter. Existing feature services delegate to adapters; HTTP, metering, privacy and
  refusal codes stay where they are.
- **One binding document.** `CapabilityBindingDocument` is the sole persisted store for scoped
  provider/feature/vendor bindings. `TenantProviderBinding` and `FeatureConfigDocument` are
  in-memory compatibility views only; they are no longer persisted or mirrored. Secrets are never
  re-encrypted during migration and existing AAD formats are preserved. A one-time startup cutover
  imports legacy rows and drops their tables; demo stores are normalised into the unified document.
- **One scope model.** `ScopeRef`/`ScopeContext` express Platform → Store → Seller → User/Customer
  scopes. Use cases resolve and authorize the scope before touching storage. Current `Tenant`
  maps to Store; `_admin`/`_platform` map to Platform. Shadow comparisons precede enforcement.
- **Layered store composition.** A store is a composition of platform → store → seller → product
  overrides over closed token/content/schema vocabularies, with revisions, preview, publish and
  rollback. No arbitrary CSS or JavaScript.
- **One flow engine and ledger.** `Platform.Flows` becomes the process engine for deal chains.
  Existing `DealPatternCatalog`/`DealPatternFlowBridge` stay behavior-compatible. Financial stages
  (negotiation, deposit, escrow) use append-only ledger entries and explicit payment plans.
- **One scoped agent runtime.** Agents are keyed by scope and use a tool registry whose tools
  declare JSON schema, required permission, scope and preview/apply/rollback semantics. Tools call
  use cases under `ScopeContext`, never raw storage. Existing Studio tools keep their names and
  schemas.
- **Projections over joins.** Domain events are published through the existing Wolverine/Marten
  outbox; read models serve dashboards and analytics. Modules stay in-process; extract a service
  only when a measured scaling or ownership boundary requires it.

## Guardrails

- No new project dependency may point from `libs/core` or `libs/kits` back into `templates` or
  `apps`.
- New capability, scope, composition and agent abstractions must be pure domain code (no HTTP,
  no Marten sessions, no provider slugs outside the provider catalogue).
- Existing pinned ceilings, provider-name vocabulary, endpoint counts, privacy inventory and
  zero-equivalence contracts remain in force. Any intentional pin change is part of the same
  commit with its reason.
- Every phase must leave the build green, keep existing public APIs/routes/documents readable,
  and be independently deployable.

## Delivery phases

0. Guardrails: architecture contract tests and this ADR.
1. Unified capability catalogue read facade over existing catalogues.
2. Capability dispatcher and provider adapters; feature dispatch becomes routing.
3. Unified binding document as the only persisted representation: one-time import of legacy rows,
   table drop, demo-store normalisation and AAD preservation.
4. Scope context, resolver and use-case pipeline with shadow mode first.
5. Layered store composition with revisions, preview, publish and rollback.
6. Flow engine unification and financial chain stages with ledger and payment plan.
7. Scoped agent runtime and tool registry; migrate existing Studio tools and add scoped tools.
8. Outbox domain events and read-model projections; formalize module boundaries.

## Consequences

- Positive: one vocabulary for platform, store and seller features; provider additions become
  adapter/data changes; scoped agents and composition reuse one pipeline; migration is incremental
  and reversible.
- Cost: legacy binding tables are removed by the one-time cutover, so old binaries cannot read the
  unified document; strict boundary tests must be maintained so compatibility views never become a
  second source of truth.
