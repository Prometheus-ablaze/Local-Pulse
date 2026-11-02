# Example data

These files are **sample / test artifacts**, not live readings. They exist to
illustrate the shape of Local Pulse's output and are safe to share.

## `steam-session.json`

An example before/after verification session captured with the original v1
prototype while Steam was running. It is included only to show the report format
that the verification feature (plan milestone D) produces.

Important caveats, which the file itself also records:

- It is **test data**, clearly labelled with `"label": "EXAMPLE / TEST DATA"`.
- Steam was already running at the first observation, so there is **no causal
  before/after baseline** — this is not evidence of any optimization.
- Working-set figures include shared pages and must not be summed as unique
  memory consumption.
- Only aggregate metrics are present; there are no file paths or account
  identifiers.
