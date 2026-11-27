# Decisions to validate before implementation
Already requested: preserve V3; add Agency and Brand/Agency team management to MVP; one identity with workspace memberships; delegated authority; no shared passwords; user requested architecture rather than new prototype.

| Decision / assumption | Proposed default | Status |
|---|---|---|
| Database engine | PostgreSQL 15+ modular monolith | Proposed |
| Identity provider | Choose managed auth or server-managed; local credential tables optional | Open |
| Roles | One predefined role per membership; Owner, marketing/account manager, content manager, finance, viewer | Proposed |
| Multiple workspace ownership | Allow one person multiple memberships; decide if one personal creator workspace per person | Open |
| Number of owners | At least one active owner; ownership transfer separately controlled | Proposed |
| Team seats / plan limits | Prior draft prices, no published entitlements yet; team capabilities in MVP | Open |
| Agency delegation | Explicit client/creator acceptance and versioned scope; no client ownership | Agreed direction |
| Dual representation | Block agency acting on both sides of same proposal by default | Proposed |
| Multiple agencies for one client | Permitted only if product policy confirms; one live mandate per pair | Open |
| Agency onboarding external clients | Require existing workspace first; future public delegation invitation flow | Proposed simplification |
| Agency owner access | All own active mandates, only granted permissions; employees assigned | Proposed |
| Commercial actions | Direct owner acceptance/completion; finance confirms actual payer/payee action, agency prior approval where required | Proposed |
| Budget cap | Do not exceed campaign commitment without explicit budget update | Proposed |
| Zero-fee collaboration | Allowed in model, no payment obligations; barter/product fulfillment not modeled | Proposed |
| Amendments | Non-financial MVP; financial/date amendments only with explicit remaining-obligation reconciliation | Open |
| Partial payments | One full installment per obligation; partial allocation future | Proposed |
| Campaign visibility | Support public/private with targeted invitations | Proposed |
| Files and media | Private object storage, metadata only; choose storage provider | Open |
| Payments | Manual tracking; not escrow or payment gateway | Agreed direction |
| Invoice/tax | Preview/external reference; confirm local legal/accounting requirements before real invoice generation | Open |
| Data retention / deletion | Soft revoke/archive and audited lawful anonymization process; legal review | Open |
| Future features | AI, automated social analytics, e-signature, native video, advanced payment protection, affiliate tracking deferred | Agreed direction |
| Public directory agencies | Professional agency profiles exist; decide whether public discovery includes agency filter | Open |
| Database enforcement | SQL basic integrity + append-only triggers; cross-row rules in transactional service and tests; optional RLS design later | Proposed |

## Explicit omissions from this physical draft
No full production RLS, API implementation, live auth or billing integrations, job/outbox delivery system, automated reconciliation/refunds, availability conflict engine, tax compliance module, legal signing, real object storage, or migration from prototype demo data. No product-specific production design review table. These are not claimed implemented. Authentication tokens/sessions should be removed from app schema if managed provider owns them. Choose providers and policies before generating final code.
