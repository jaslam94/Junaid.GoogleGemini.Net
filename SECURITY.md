# Security Policy

## Supported Versions

Only the latest patch release of each package receives security fixes. There is no long-term
support branch. The Gemini API changes quickly, so security and correctness fixes land on top of
the current major version. We do not backport them to older ones.

| Package | Supported |
|---|---|
| `Junaid.GoogleGemini.Net`, latest release | Yes |
| `Junaid.GoogleGemini.Net.Extensions.AI`, latest release | Yes |
| Any older release, including 5.x | No, upgrade |

Check the [changelog](ROADMAP.md) before you upgrade. If you are on 5.x, also read the
[migration guide](docs/articles/migration-v5-to-v6.md), because v6 has breaking changes.

## Reporting a Vulnerability

Please do not open a public GitHub issue for a security vulnerability.

Instead, report privately using one of these channels:

1. Preferred: [GitHub Security Advisories](https://github.com/jaslam94/Junaid.GoogleGemini.Net/security/advisories/new)
   for this repository. This keeps the report private until a fix ships and lets us collaborate
   on a coordinated disclosure and CVE if warranted.
2. Email: aslam.junaid786@hotmail.com with a subject line starting `SECURITY:`.

Please include:

- A description of the vulnerability and its potential impact.
- Steps to reproduce, or a minimal repro project/snippet.
- The affected version(s).
- Whether the issue is in this library's code or in how it wraps the underlying Gemini API.

### What to expect

- Acknowledgment: within 3 business days.
- Triage: I will confirm whether the report is in scope and how severe it is, and tell you the plan.
- Fix: for a confirmed vulnerability, I aim to ship a patch release and publish an advisory
  within 14 days of confirmation, sooner for critical issues. Complex fixes may take longer. I will
  keep you updated.
- Credit: with your permission, we will credit you in the advisory and release notes.

## Scope

In scope:

- The library's own code: HTTP handling, serialization, auth header/key handling, rate limiting,
  cost governance, retry/resilience logic, and the `IChatClient`/`IEmbeddingGenerator` adapters.
- Dependency vulnerabilities introduced via this library's package references.

Out of scope:

- Vulnerabilities in the Google Gemini API itself. If you find one there, report it to
  [Google's Vulnerability Reward Program](https://bughunters.google.com/) instead.
- Issues that require an attacker to already have your Gemini API key or full control of your
  process. This is the same trust boundary as any other HTTP client library.
