---
name: crewvoice-dotnet-authentication
description: Use this skill when the user asks about "sign-in", "Entra ID", "Azure AD", "JWT", "bearer token", "app roles", "HR role", "Employee role", "authorization policy", "RequireAuthorization", "current user", "ICurrentUser", "/api/me", "Microsoft Graph", "employee count", "employee list", "Managed Identity for Graph", "MSAL scopes", or how authentication and authorization work in the Crew Voice backend.
---

# Authentication and Authorization: Entra ID, JWT, Graph

Crew Voice uses Microsoft Entra ID for sign-in in both React portals (MSAL) and validates the Entra **access token** on every API call. Authorization is **app roles** (assigned by IT in Entra) + resource checks in handlers. The **Identity module is stateless**: it turns the token into roles, an HR actor for auditing, and one-way HMAC keys, and reads the employee count/list from Microsoft Graph. It stores nothing.

Load `references/auth-patterns.md` for:

1. **Entra setup the code expects**: API app registration, app roles, SPA registrations, scopes
2. **JWT validation**: Microsoft.Identity.Web, issuer/audience/tenant, role claims
3. **Policies**: `Policies.Employee`, `Policies.Hr`, fallback deny
4. **`ICurrentUser`**: what other modules may know about the caller
5. **`/api/me`**
6. **Microsoft Graph**: employee count and list with Managed Identity
7. **Local development and tests**: test auth handler, fake tokens
8. **Don'ts**

## How to use

1. Load `references/auth-patterns.md`.
2. Roles are **Employee**, **HR** and **HR Admin**, with Entra app-role values `Employee`, `CrewVoice.HR` and `CrewVoice.HRAdmin` (decided, PR #12). HR Admin has everything HR has, plus the read-only audit log. Use the `Roles.Employee` / `Roles.Hr` / `Roles.HrAdmin` constants only and don't hard-code strings elsewhere.
3. Put role checks on route groups (`RequireAuthorization(Policies.Hr)`) and resource checks in handlers.
4. Never read the `oid` outside the Identity module.

## No anonymous group (C-3, resolved)

Every request carries an Entra token. There is no anonymous endpoint group, no `Authorization`-rejecting guard and no access codes. Feedback anonymity comes from the owner index.
