# CI and the Unity license

Everything is built on GitHub-hosted runners; nothing is built on our machines.

## 1. Activate a free Personal license

1. Install Unity Hub and sign in with the account that owns the project.
2. `Unity Hub -> Preferences -> Licenses -> Add -> Get a free personal license`.
3. Export the license file:
   - Windows: `C:\ProgramData\Unity\Unity_lic.ulf`
   - macOS: `/Library/Application Support/Unity/Unity_lic.ulf`
   - Linux: `~/.local/share/unity3d/Unity/Unity_lic.ulf`

## 2. Add repository secrets

`Settings -> Secrets and variables -> Actions -> New repository secret`:

| Name | Value |
|---|---|
| `UNITY_LICENSE` | the full text of `Unity_lic.ulf` |
| `UNITY_EMAIL` | the Unity account email |
| `UNITY_PASSWORD` | the Unity account password |

The workflow uses `game-ci/unity-builder`. If `UNITY_LICENSE` is missing it prints *license missing* and exits
successfully, so forks and PRs do not show red for an infrastructure reason.

## 3. What runs

| Workflow | Trigger | Does |
|---|---|---|
| `unity-webgl.yml` | push to `main`, PR, manual | EditMode tests, WebGL build, artifact, Pages deploy on main |
| `ci.yml` | push, PR | JSON/YAML validity, asset manifest hashes, docs link check |

## 4. Publishing

`main` deploys the WebGL build to GitHub Pages (`https://<owner>.github.io/open-city/`). Enable Pages with source
"GitHub Actions" once in repository settings.
