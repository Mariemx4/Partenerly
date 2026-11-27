# Campaign, proposal and collaboration lifecycle
## Campaigns
Brand creates draft with title, objective, dates, budget, platforms, brief and requirements. Agency can create on behalf of authorized brand. Publish after validation; private campaigns only visible to invited creators. Creator applies once with fee, approach, portfolio and availability. Brand shortlists/declines/creates proposal; application is not an agreement. Close prevents new applications, does not cancel ongoing partnerships. Campaign can contain many collaborations via proposals.campaign_id; no name matching. Campaign assignments are internal responsibilities, not access grants. Check resource scope and member role first; assignments cannot extend authorization.
## Offer negotiation
Brand/Creator or delegated agency initiates proposal. Create proposal and version 1 + specifications in one transaction. Draft not visible to counterparty. Offer sent only when valid/authorized. If agency must get prior approval, set client_approval; represented party approves exact version before send. Sending constitutes initiating party's acceptance of that version for purposes of later agreement: record proposal_decisions accept for initiating side, in addition to authorize_send if applicable. Counteroffer creates new version; previous versions and decisions never deleted/edited; no prior acceptance carries forward. The author of new version is the initiating party for that version; it must be distinct from receiver for final acceptance. Decline/withdraw/expiry terminal unless new negotiation created. Notifications after commit.
```mermaid
stateDiagram-v2
 [*] --> draft
 draft --> client_approval
 draft --> sent
 client_approval --> sent : authorize exact version
 client_approval --> declined
 sent --> counteroffer
 counteroffer --> client_approval : delegated revision
 counteroffer --> sent : new version issued
 sent --> accepted
 sent --> declined
 sent --> withdrawn
 sent --> expired
 counteroffer --> declined
 counteroffer --> withdrawn
 counteroffer --> expired
```
Implementation: lock proposal row, require expected latest version number (optimistic concurrency), validate both parties and dates, no stale acceptance or double agreement. Validate both acceptance decisions are from opposite contracting parties with appropriate authority. Insert agreement referencing exact immutable version; for initial proposal create one collaboration, copy deliverable specs, create installments and update application status; for amendment link existing collaboration. Check budget using campaign lock and committed amounts of current agreements; recommended reject over-budget unless owner confirms explicit campaign budget change. Budget threshold is a proposed rule. Transaction all-or-nothing, idempotency key at API layer (or unique proposal/version plus deterministic response). Race: simultaneous acceptance/counteroffer must yield one winner, other 409. No e-signature in MVP.
## Amendments
New amendment proposal references existing collaboration using amendment_requests. Same brand/creator. Lock collaboration, require active status, retain old agreements and paid records. Accepted version becomes next agreement revision. For financial/date changes compute delta against current effective total; cannot erase paid or reported obligations. Recommended MVP policy: allow mutually accepted non-financial changes; for amount/date changes require explicit reconciliation of remaining obligations in same transaction or reject with reason. Design records support future reconciliation but automated reconciliation not shipped in DDL. Never silently alter deadlines or financial amounts. New requirements become deliverables linked to new agreement; cancel old unstarted tasks only if mutually agreed. Operational tasks may be added without changing contractual price/scope; material changes require amendment.
## Deliverables and content
Creator submits version plus file(s) or link, status submitted. Brand reviews exact latest version, approves or requests changes with feedback. If changes requested, creator uploads new immutable submission; check revision limit (extra rounds require amendment or mutual authorization). Lock deliverable for numbering; old submissions remain visible to participants. Approve only latest submission; publication URL only for approved version. Distinguish operational task/brief approval vs content submission: brief can be approved by submitting a document/link as appropriate. Deadline changes logged. Performance report version with manual metrics and measurement date; no fabricated API metrics. Files authorized via collaboration_files or submission_files and linked collaboration. Assignment doesn't grant scope.
```mermaid
stateDiagram-v2
 [*] --> pending
 pending --> submitted
 submitted --> approved
 submitted --> changes_requested
 changes_requested --> submitted
 approved --> published
```
## Completion and cancellation
Each party confirms completion only after all required deliverables approved/published (or mutually cancelled) and all noncancelled creator obligations paid. Reset confirmations on material changes. Lock collaboration; on both decisions set completed and timestamp. Distinguish unrelated agency service fees from collaboration creator payment; unresolved dispute blocks completion. One rating per side after completed, 1–5 and comment; reviewer/reviewee must be opposite actual parties; no self review. Cancellation request to other party/admin; mutual agreement or recorded moderation resolution required. No automatic refunds or deletion. Preserve financial history and record any explicit outstanding settlement. Reopen cancelled/completed only via agreed recovery process (not modeled in MVP). Relationships = saved profiles + past completed partnerships + received reviews.
