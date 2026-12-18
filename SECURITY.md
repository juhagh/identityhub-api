# Security policy

## Supported versions

IdentityHub is a portfolio project without versioned releases. Only the latest commit on `main` receives security fixes.

## Reporting a vulnerability

Please don't open a public issue for security problems.

Report vulnerabilities privately through GitHub instead: on the repository's **Security** tab, choose **Report a vulnerability**. Include:

- what the vulnerability is and where it is (endpoint, file or dependency)
- steps to reproduce it, or a proof of concept
- the impact you'd expect, for example token forgery or session takeover

## What to expect

- An acknowledgement within 3 working days.
- An initial assessment within 10 working days, including whether the report is accepted.
- For accepted reports, a fix on `main` and a published GitHub security advisory, crediting you unless you'd prefer not to be named.

## Scope

In scope: the code in this repository, its Docker image and its GitHub Actions workflows.

Out of scope: vulnerabilities in third-party packages that are already publicly disclosed (Dependabot and the NuGet audit handle these), and findings that depend on the example development secrets in `appsettings.Development.json` and `compose.yaml`.
