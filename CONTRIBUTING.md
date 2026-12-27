# Contribution conventions

## Branch names

Use English, lowercase words separated by hyphens:

`<type>/<short-description>`

| Type | Use for | Example |
| --- | --- | --- |
| `feature` | New behavior or a user-facing capability | `feature/tv-launcher-icon` |
| `fix` | Bug fixes | `fix/background-scaling` |
| `refactor` | Internal changes without changing behavior | `refactor/asset-layout` |
| `docs` | Documentation only | `docs/smb-setup` |
| `chore` | Build, tooling, or maintenance | `chore/android-signing` |

Create each branch from the agreed base branch. Keep one coherent change per branch. Existing branches may retain their names.

## Commit messages

Use Conventional Commits: `type(scope): summary` or `type: summary` when a scope adds no value.

Use `feat`, `fix`, `refactor`, `docs`, or `chore` as appropriate. Write the summary in English, in the imperative mood, without a final period. Keep it short and describe the change.

Examples:

- `feat(tv): add launcher banner`
- `fix(background): preserve pixel edges`
- `refactor(assets): consolidate background images`

Keep commits focused. Include a body when the reason for a change needs explanation. Never commit local signing keys, credentials, build outputs, or device screenshots.
