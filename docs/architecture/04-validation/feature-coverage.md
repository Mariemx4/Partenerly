# Traceability — preserve integrated V3.1
The integrated HTML was inspected: public navigation/auth, role-specific workspace navigation, profile tabs, campaigns, proposals, collaboration tabs, calendar, finances, relationships, admin, team, agency and review. It is a simulation (not backend contract). The following mapping ensures we don't lose existing product areas when implementing. Additional schema choices are identified in decisions.md.

| V3.1 feature | Data / implementation location |
|---|---|
| Landing, how it works, footer | Static localized content, no domain table required |
| Plans | plans, plan_entitlements, subscriptions; unpublished until approved |
| Registration, verification, login, recovery | users, auth_identities, auth_tokens, sessions, terms_acceptances, workspaces, memberships |
| Workspace switching / overview | active memberships, user_preferences; authorized derived queries |
| Brand/Creator/Agency profile and settings | workspaces + type profile, user_preferences, workspace_languages, workspace_availability |
| Public/private discovery, filters | workspaces, categories, workspace_categories, social_accounts, audience_snapshots, rate_cards, visibility |
| Portfolio, audience, social, rates, reviews, media kit | portfolio_items, audience_snapshots, social_accounts, rate_cards, reviews; media kit composed from authorized data |
| Saved / past partners | saved_profiles, collaborations, reviews |
| Campaign list/create/edit/publish/applications/shortlist | campaigns, campaign_platforms, campaign_requirements, campaign_applications, campaign_invites |
| Campaign responsibility / assignment | campaign_assignments, memberships |
| Proposals/negotiation | proposals, proposal_versions, proposal_deliverables, proposal_decisions |
| Collaboration overview / agreement / amendments | collaborations, agreements, amendment_requests, proposal_versions |
| Deliverables / content review / publication | deliverables, deliverable_assignments, submissions, submission_files, content_reviews, publications |
| Collaboration files | files, collaboration_files |
| Collaboration meetings / calendar / availability | calendar_events, event_participants, workspace_availability |
| Collaboration results | performance_reports (manual) |
| Collaboration payments / finance / invoices | payment_obligations, payment_reports, invoice_records |
| Collaboration activity / audit | actor_contexts, activity_logs |
| Completion / cancellation / reviews | completion_decisions, cancellation_requests, reviews, moderation_cases |
| Inbox / messages / attachments | conversations, conversation_participants, messages, message_attachments, conversation_read_states |
| Notifications | notifications |
| Brand team / Agency team | memberships, roles, permissions, role_permissions, invitations |
| Agency client authorization / client switch | agency_mandates, mandate_versions, mandate_permissions, client_assignments, invitation_mandates |
| Creator representation / agency creator network | agency_mandates, creator_network |
| Agency fees, client budgets, reporting | client_budget_records, payment_obligations, performance_reports, authorized aggregations |
| Admin verification / reports / disputes / user moderation | platform_admins, moderation_cases, moderation_evidence, moderation_decisions, workspaces, users |
| Future features | Static roadmap; intentionally deferred, not deleted |
| Prototype design review | Design-only tool; not part of production data schema unless requested |

No feature is deliberately removed from V3.1; data model changes (universal login, immutable snapshots, IDs instead of names) are production corrections. Feature coverage is a mapping, not an implemented feature test.
