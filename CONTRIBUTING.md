# Contributing
Feel free to improve the library!

I want to make contributing to this project as easy and transparent as possible. You can help by:

- Reporting a bug
- Documenting code
- Submitting a fix
- Refactoring code
- Proposing new features
- Becoming a maintainer

AI agents build much of this library. See [AI-assisted development](README.md#ai-assisted-development).

## Guidelines for Pull Requests

1. Fork the repo and create your branch from `master`.
2. Adhere to the established code style within the project.
3. Use meaningful commit messages.
4. Ensure your changes do not break existing functionality. On Windows, the unit tests also run on
   .NET Framework 4.8 (`-f net48`). CI does the same.
5. If you add code that needs tests, add tests.
6. If you add a feature, update the documentation. Follow the writing rules in [CLAUDE.md](CLAUDE.md).

## Run the tests

```shell
dotnet test tests/Junaid.GoogleGemini.Net.Tests/Junaid.GoogleGemini.Net.Tests.csproj -c Release
```

The live tests call the real Gemini API. They skip themselves when no key is set. To run them, set
`GeminiApiKey` and run the `Junaid.GoogleGemini.Net.IntegrationTests` project. Some tests need a key
with billing. They stay skipped unless you also set `GeminiPaidTier=1`.

## Report bugs using [Github issues](https://github.com/jaslam94/Junaid.GoogleGemini.Net/issues)
We use GitHub issues to track bugs. Report a bug by [opening a new issue](https://github.com/jaslam94/Junaid.GoogleGemini.Net/issues/new). 

Please write the bug report in the description. Here is an [example](https://gist.github.com/czottmann/3402842) of a bug report that would be helpful.

A good bug report usually has:

- A quick summary and/or background
- Steps to reproduce
  - Be specific!
  - Give sample code if you can.
- What you expected would happen
- What actually happens
- Notes (possibly including why you think this might be happening, or stuff you tried that didn't work)
- Any attachments (like screenshot)

## License
By contributing, you agree that we will license your contributions under the project's MIT License.