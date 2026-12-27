# FeralBool.BlazorQuery verification map

Use the [driver](../SKILL.md) from the repository root. Set `$verify = '.agents/skills/verify/verify.ps1'` and run `pwsh -NoProfile -File $verify -Doctor`. Build `FeralBool.BlazorQuery.slnx` in Release mode for assembly checks. The [sample](../../../../samples/Directory/README.md#run-the-checks) covers both interactive hosts.

| Journey | Available proof | Further evidence |
| --- | --- | --- |
| [Register and observe](profiles.md) | Folder imports, Razor locals, partial class and typed fetchers compile | Real rerenders, navigation, disposal |
| [Typed cache](cache.md) | Inference and three prohibited uses | Real client reads, request counts, scope isolation |
| [Dependent reads and paging](paging.md) | Branches, typed filters and paging controls compile | Selection changes and placeholder behavior |
| [Save, remove and refresh](writes.md) | Both mutation shapes and injected client compile | Write counts, refresh and error recovery |

Use a new invocation for each proof run. One full build covers all mapped syntax paths. Report the mode, revision, evidence directory and which entry points actually ran. The feature ID and its source filename identify the example in the transcript. Preserve unsuccessful attempts. A setup failure, an unrelated compiler error or an unavailable host cannot satisfy a negative test.

Each feature file lists the developer entry points, the exact command, proof criteria and missing prerequisites. Follow the [renderer handoff](../../../../docs/implementation-handoff.md) on WASM and Interactive Server before marking a UI journey verified.
