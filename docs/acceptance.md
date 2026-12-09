# Acceptance walkthrough

Use the normal sign-in screen in separate browser profiles. The shared local password and account list are in the root README.

1. Register a fresh account, open its confirmation message in Mailpit and sign in. Update the profile, select public visibility and find it by city in Discover. Use password recovery to set a new password.
2. Sign in as **Atelier Sable**, create a campaign and copy its URL. Sign in as **Ons Visuals**, open the campaign, propose a scope and fee. The publisher receives a database notification.
3. As the publisher, counter with a revised fee. As the creator, inspect **Offer history** and accept the new terms. A third, unrelated workspace should receive HTTP 404 at the partnership URL.
4. Send a message and schedule a UTC meeting. Both participants can find it under **Calendar**. Submit a deliverable link, request changes, resubmit and approve. Review the other workspace after completion.
5. Report an external transfer as the publisher and confirm receipt as the creator. Check **Finances** and the receipt status. No money moves through Partnerly.
6. Sign in as **grain@partnerly.example** and open **Clients**. Use **+ Invite client** to send mandate terms to **kiln@partnerly.example** (Atelier Sable) with the *Campaigns* permission. As Atelier Sable, open **Agency access**, review the proposed terms and authorize them. Back in the agency, switch to the client workspace from the client's page and create a draft brief: it belongs to Atelier Sable. As the brand, revoke the mandate under **Agency access**. The agency's next request to that brief returns 404, the client leaves its workspace selector, and the brief stays visible to the brand.
7. Check a narrow mobile viewport. The menu opens from the header, quick links sit at the bottom, and the final form button remains reachable. Reload a detail page to verify its route is durable.
8. Restart the application with the same PostgreSQL volume. Accounts, accepted terms, messages, grants and read notifications should persist.
9. As **Maison Bloom**, open **Team members** and invite a fresh, confirmed account as *Viewer*. Open the link from Mailpit while signed in as that account: it joins the workspace, can read campaigns and partnerships but cannot publish, message or record payments. Use the link again: it is refused. Remove the member as the owner: the member's next request is denied.
10. Sign in as **admin@partnerly.example**. The account has no workspace and opens **Platform oversight**. Under *Directory visibility*, hide a profile and check it disappears from Discover. The change appears in the `AuditEntries` table.

## Package verification

The Release web application was published and exercised against PostgreSQL 16 and Mailpit. Browser checks covered registration, email confirmation, password reset, campaign publication, two-sided negotiation, messages, submission, approval, payment reporting and confirmation, reviews, notification navigation and agency delegation. An unrelated account received 404 for a private partnership. Desktop and mobile layout checks covered 1280 px and 390 px widths. Docker Compose configuration was validated separately. The verification environment ran the services as local processes.
