# Security design

**English** | [繁體中文](SECURITY.zh-TW.md)

This version has not had a third-party security audit or penetration test. An internal scan and penetration test was
run on 2026-12-05; see the [test report](TEST_REPORT.zh-TW.md) (Traditional Chinese).

## Users

- ASP.NET Core Identity (PBKDF2 hashes); passwords need 12 or more characters with upper case, lower case and a digit;
  5 failures in a row lock the account for 15 minutes.
- No default account or password. Failed sign-ins give the same message, to prevent account enumeration.
- Cookie: HttpOnly, SameSite=Strict, Secure in production, 8-hour sliding expiry. A role change or disabling an account
  ends existing sessions within one minute.
- Role-based access through permission claims (`Permissions` / `RolePermissions`). The last active administrator cannot
  be disabled or demoted.
- MFA, LDAP/AD and SSO are **not supported**.

## Web protection

- CSRF: every non-GET API call authenticated by cookie needs an antiforgery token.
- CORS allows no other origin by default (`Security:AllowedOrigins`).
- Headers: CSP (scripts from the same origin only; styles need `unsafe-inline` because of the UI component library),
  `X-Frame-Options: DENY`, `nosniff`, `no-referrer`; API responses are `no-store`.
- Rate limits: sign-in, registration, each agent credential, each IP address. Agent calls have their own per-address
  budget (`RateLimits:AgentPerIpPerMinute`, default 30000) because many agents may share one NAT address; other requests
  use `RateLimits:PerIpPerMinute` (default 3000).
- The real-time hub accepts only its own origin or one in `Security:AllowedOrigins`. A user's open connections are closed
  when the account is changed, the password changes or the user signs out. A reverse proxy must pass the original `Host`.
- One agent may hold at most `Agents:MaxSeriesPerAgent` (default 10000) distinct metric series within the raw retention
  period, and may start a series only with a sample at most one day old. Samples beyond that are rejected and logged.
- NUL characters are removed from request bodies and refused in query strings; unusable entries in agent data are dropped.
- Input is validated with FluentValidation; database access uses EF Core and parameterised SQL; wildcards in search text
  are escaped.
- HTTPS: `Security:RequireHttps` (true by default outside Development). API requests over HTTP are **refused** rather
  than redirected, and HSTS is enabled. The Docker Compose setup for evaluation turns this off and listens on
  127.0.0.1 only.

## Agents

- Registration needs a token created by an administrator: 256 random bits, single use (also under concurrency), valid
  for at most 7 days, stored only as a hash. For its own agent, the standalone program gets a one-hour token from a
  local server command, which, like `create-admin`, needs the server's configuration and database access.
- Each agent has its own 256-bit secret; the server stores only its SHA-256 (a high-entropy random value needs no slow
  hash).
- Two-step rotation: the old secret is revoked only after the new one is first used, so a lost response does not cut an
  agent off. Revocation takes effect immediately.
- Credential storage: DPAPI on Windows (for the account running the agent); on Linux a dedicated account and mode `0600`
  (**not encrypted**, readable by root).
- By default an agent refuses plain HTTP to a server that is not on loopback, and it follows no redirects. The token
  file is deleted after registration.
- The server does not accept `device.up`, `probe.*` or `snmp.*` from agents. An agent can still report any other value
  about its own device: a compromised host can forge **its own** metrics.

### Client certificates (optional second factor)

Set `Security:AllowAgentCertificates=true` on the server (with Kestrel terminating TLS) and
`Agent:ClientCertificatePath` on the agent (PFX; give the password in the `Agent__ClientCertificatePassword`
environment variable). The server records the SHA-256 fingerprint at registration and requires it from then on. Trust
comes from pinning the fingerprint; the certificate chain is not validated. To change certificates, clear the binding in
the agent policy and enroll again. This feature is verified by handler-level tests and **not by a real mTLS
handshake**. Terminating TLS at a reverse proxy or IIS needs separate setup; forwarding certificates in headers is not
supported.

## Third-party credentials and secrets

- SNMP passwords and community strings, vSphere passwords and webhook signing secrets are encrypted with ASP.NET Data
  Protection and never returned by the API. Changing a target address requires entering them again, so that a stored
  password is not sent to another host.
- The key folder `DataProtection:KeyDirectory` **must be backed up and access-restricted**; without it stored secrets
  cannot be decrypted. On Windows the keys are protected with machine-level DPAPI (in principle other programs on the
  machine could decrypt them, so file permissions are still needed). **On Linux and in containers the key files are not
  encrypted** and rely on file permissions (a warning is logged at startup).
- The SMTP password and database connection string come from environment variables or protected configuration; `.env`
  is in `.gitignore`.
- Event messages, diagnostics and audit details are masked by patterns (`password=`, `token`, credentials in URLs and so
  on). Pattern masking **cannot guarantee** to catch every secret. Windows event logs and the journal can contain
  sensitive information; set `Agent:CollectEvents=false` if you do not need them.
- The process list holds names and usage only, not command lines. For IIS only the identity type and account name are
  read, never passwords.

## Read-only

There is no remote execution, repair, service restart, firewall change or VM change. For vSphere only queries and
sign-in and sign-out are called (covered by tests); SNMP uses only GET and GETBULK.

## Abuse of checks

A check target must be a single host (CIDR blocks, ranges and lists are refused), only administrators can create
checks, and link-local (including cloud metadata) and multicast addresses are blocked. Internal addresses are
legitimate targets, so **an administrator can make the server connect to any single internal endpoint**; limit this with
network rules for the server. Webhooks use the same block list and follow no redirects.

## Audit

Sign-ins (including failures) and changes to users, devices, groups, agents, rules, notification channels, alerts,
checks, SNMP, hypervisors, topology and settings are written to `AuditLogs`. The audit table has no tamper protection:
anyone with database access can change it.

## Checklist before going live

1. Enable HTTPS with a valid certificate, keep `Security:RequireHttps=true`, and set `AllowedHosts`.
2. Give the database a dedicated account, use TLS, restrict where connections come from, and back it up regularly.
3. Protect and back up the key folder.
4. Remove the bootstrap password after the first sign-in.
5. Turn on `Security:TrustForwardedHeaders` only behind a reverse proxy, and list `KnownProxies` (otherwise audit IP
   addresses and rate limits see the proxy's address).
6. Restrict what the server can connect to.
