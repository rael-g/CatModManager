# Publishing the SDK and our plugins

`.github/workflows/publish.yml` publishes to nuget.org when a tag is pushed: `sdk/v<version>` for
`CatModManager.PluginSdk`, and `plugin/<id>/v<version>` for one of ours. SaveManager is not published.
No API key is stored anywhere: nuget.org gives the job a temporary one.

## Once

1. On GitHub, in the settings of the repository, create an environment named `nuget`. Require an
   approval on it to have each publication wait for yours.
2. On nuget.org, signed in as `raelg`, open **Trusted Publishing** from the menu of the user name and
   add a policy:

   | Field | Value |
   |---|---|
   | Repository Owner | `rael-g` |
   | Repository | `CatModManager` |
   | Workflow File | `publish.yml`, the file name with no path |
   | Environment | `nuget` |

   Choose yourself as the owner of the policy. Where it asks for scopes, allow publishing new packages
   as well as new versions, for `CatModManager.PluginSdk` and `CmmPlugin.*`.

A new policy may show as active for 7 days only, which nuget.org says usually happens with private
repositories. A successful publication makes it permanent, and the 7 days can be started again.

## Every time

1. Raise the version and merge it into `main`:
   - SDK: `PluginSdkVersion` in `Directory.Build.props`. If the API changed, record it with
     `eng/api.sh --update` and commit `eng/sdk-api.txt` too.
   - A plugin: `<Version>` in its project.
2. Try it here, which does everything but the push:

   ```bash
   git fetch origin
   eng/publish.sh pack sdk/v0.1.0 "$(mktemp -d)"
   ```

3. Tag that commit of `main` and push the tag, one at a time:

   ```bash
   git tag sdk/v0.1.0 && git push origin sdk/v0.1.0
   ```

**The SDK goes first.** A plugin is refused until the SDK version it asks for is on nuget.org, which
takes a while after the SDK is pushed. Then:

```bash
git tag plugin/CmmPlugin.NexusMods/v0.1.0 && git push origin plugin/CmmPlugin.NexusMods/v0.1.0
```

GitHub starts no workflow for tags when more than three are pushed at once, so push them one by one.

The job refuses a tag that names no plugin of ours, a version that is not that of the project, a
commit that is not on `main`, a version already on nuget.org, and an SDK whose API is not the recorded
one. A refused tag can be deleted and made again.

The package of the application, for Windows or Linux, holds no plugin, which `eng/ci.sh` checks.
