# Deploy the private run archive to Cloudflare staging

Use Windows PowerShell from the current working copy.
Use Node 24 and the project's installed Wrangler. Keep the production
`wrangler.jsonc`, DNS, production KV and Git deployment branch unchanged.
This creates a separate publicly reachable workers.dev test site. Its run API
requires credentials. Leaderboards are simulated. Use only synthetic test data.

## 1. Sign in and confirm the Cloudflare account

```powershell
Set-Location C:\Users\Owner\git\ddo-builds
npx wrangler login
npx wrangler whoami
```

Skip login if already authenticated. If you have more than one account, select
the intended account with `$env:CLOUDFLARE_ACCOUNT_ID = 'your account ID'`.
Confirm Workers and R2 are enabled. Cloudflare may require billing details
for R2. Review any charges before accepting. Check that your account has a
workers.dev subdomain. No custom domain is needed.

## 2. Create dedicated resources once

```powershell
npx wrangler d1 create ddo-runs-staging --no-update-config
npx wrangler kv namespace create ddo-share-staging --no-update-config
npx wrangler r2 bucket create ddo-traces-staging --no-update-config
```

Record the D1 database UUID and KV namespace ID. Keep the bucket private.
Never configure a blanket expiry on the bucket or on `replays/`. Completed
runs use the original compressed objects. The staging Worker runs an hourly
cleanup for expired sessions. Sessions expire after 24 hours. An older rule
limited to `staging/` does not affect the current format.

## 3. Configure the separate Worker

Replace the two strings below with the returned IDs. These are resource IDs,
not passwords. The generated local config is ignored by Git.

```powershell
$dbId = 'PASTE D1 UUID'
$kvId = 'PASTE KV ID'
if ($dbId -notmatch '^[a-f0-9-]{36}$' -or $kvId -notmatch '^[a-f0-9]{32}$') { throw 'Check the two staging IDs' }
$config = Get-Content .\wrangler.staging.example.jsonc -Raw
$config = $config.Replace('REPLACE_STAGING_D1_UUID',$dbId).Replace('REPLACE_STAGING_KV_ID',$kvId)
[IO.File]::WriteAllText((Join-Path $PWD 'wrangler.staging.jsonc'),$config)
```

The template includes the database, private bucket, build-sharing KV,
static assets and two rate limiters. Confirm namespace IDs 2001 and 2002
are unused by other rate limiters in this account. Adjust them if necessary.

## 4. Migrate and deploy

Run one command at a time. Stop on errors. Verify that the target is
`ddo-runs-staging` before approving all eight migrations. The dry run must
show the two staging storage names and the dedicated KV ID.

```powershell
npm run build
npx wrangler d1 migrations apply RUN_DB --remote --config wrangler.staging.jsonc
npx wrangler deploy --dry-run --config wrangler.staging.jsonc
npx wrangler deploy --config wrangler.staging.jsonc
```

Always pass the staging config. A bare deploy uses the production Worker.
If Wrangler prompts for an account subdomain, configure workers.dev in
Cloudflare Workers & Pages first.

## 5. Verify access

Use the HTTPS origin printed by Wrangler, without a trailing slash.

```powershell
$site = 'https://ddo-builds-staging.YOUR-SUBDOMAIN.workers.dev'
curl.exe -i "$site/api/runs/quota"
```

Expect HTTP 401 and `authentication required`. An archive 404 indicates
missing bindings. A 200 HTML response suggests the SPA handled the API request.
Open `/leaderboards` on the same site to verify the frontend.

## 6. Sign in on staging

Set AUTH_ORIGIN to the exact HTTPS origin without a trailing slash, and
DISCORD_CLIENT_ID to the app ID. In the Discord developer portal under
OAuth2 → Redirects, register the origin followed by
`/api/auth/discord/callback`. Use a separate redirect for each environment.
The Worker uses S256 PKCE with the identify scope. It stores the Discord
user ID and username, discards provider tokens and creates a 30-day session.

Use DdoMeter_Dev_Staging_0.13.0.zip for staging. Choose Settings → Connect
Discord. Confirm the matching code on the account page within five minutes.
This replaces any previous meter connection for the account. A Windows
user-scoped encrypted credential expires after 30 days. Use Disconnect meter
on /account to revoke it sooner. Release builds use https://ddo-builds.com
and a separate credential. Only the development configuration targets staging.
Signing out ends just the browser session. A meter key can upload, view
quota and redeem a limit invitation. It cannot read or delete the archive
or issue invitations.

## 7. Optional private archive test credential

This creates one non-admin account with a 7-day credential. Keep this
PowerShell session open. It holds the token in memory. Only its digest is
stored in D1. Never post the bearer token or a browser login code in chat.

```powershell
$token = node -e "console.log(require('node:crypto').randomBytes(32).toString('hex'))"
$hash = [Security.Cryptography.SHA256]::Create()
$digest = [BitConverter]::ToString($hash.ComputeHash([Text.Encoding]::UTF8.GetBytes($token))).Replace('-','').ToLowerInvariant()
$hash.Dispose()
$sql = "INSERT INTO trace_tokens(token_sha256,owner_id,expires_unix) VALUES ('$digest','pilot-staging-1',unixepoch()+604800)"
npx wrangler d1 execute RUN_DB --remote --config wrangler.staging.jsonc --command $sql
Invoke-RestMethod "$site/api/runs/quota" -Headers @{ Authorization = "Bearer $token" }
```

A new account should have three uploads remaining. Do not reuse this credential
for admin links. To revoke it immediately, run the following in the same session.

```powershell
npx wrangler d1 execute RUN_DB --remote --config wrangler.staging.jsonc --command "DELETE FROM trace_tokens WHERE token_sha256='$digest'"
Remove-Variable token
```

## Testing

DDOMeter 0.13.0 sends a summary and a replay in one operation. Test with
synthetic data first. For a supervised in-game test, connect the development
build and choose Upload Trace. Review scope and duration before uploading.
The public leaderboard still uses mock data.

Observe CPU usage on individual part writes, which validate and compress one
event array at a time. Completion checks metadata and commits the client
summary without reading replay bodies. The local emulator does not establish the production CPU budget.
[Cloudflare Worker limits](https://developers.cloudflare.com/workers/platform/limits/)
list 10 ms per HTTP request on Free and 30 seconds by default on Paid.
Do not assume the large replay will fit Free. Evaluate that result before
changing plans or redesigning completion.

See [Cloudflare D1 migrations](https://developers.cloudflare.com/d1/reference/migrations/)
and [R2 lifecycle rules](https://developers.cloudflare.com/r2/buckets/object-lifecycles/).