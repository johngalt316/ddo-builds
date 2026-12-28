# Production deployments

Deploy production through GitHub. Push the reviewed changes to `master` and
let Cloudflare Workers Builds publish them. Check the GitHub build and verify
the affected feature on `https://ddo-builds.com`.

Only deploy production from a local checkout when the user explicitly requests
a local production deployment for that release. A general deployment request,
a failed automatic build, or a saved Wrangler login does not grant that exception.
For staging, always specify `--config wrangler.staging.jsonc`.
