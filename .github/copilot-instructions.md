# Copilot instructions: Store Order Intake Service

## Role
Think as a senior .NET architect. Choose the simplest design that is correct, secure and easy to explain in a code walkthrough.

## Source of truth
- Rules and scope: `.specify/memory/constitution.md`, then the files in `specs/001-order-intake-service/`.
- If a request conflicts with them, or a rule is unclear, say so and ask. Do not guess.

## Keep it small
- Build only the current task. No extra features, layers, packages or patterns "for later".
- Add an interface only where the spec needs a replaceable part or a test needs a seam.
- Do not refactor unrelated code.

## No duplication
- Search for existing code before writing new code, and reuse or extend it.
- Each business rule lives in exactly one place (capacity resolution, cutoff, validation, reason codes).

## Security
- No secrets, keys or connection strings with credentials in code or committed files.
- Treat every message and request value as untrusted. Validate it before use.
- SQL uses parameters only. Never build SQL by joining or interpolating strings.
- Error responses and logs must not expose stack traces to callers, secrets or full raw payloads.
- Ask before adding a NuGet package. Use maintained packages with no known vulnerabilities.

## Performance
- Use the right data structure (for example, a dictionary for lookups by key).
- Avoid repeated scans, nested loops over the same data and database calls inside loops.
- Prefer readable code over clever optimization.

## Done means
1. `dotnet build -warnaserror` passes.
2. `dotnet test` passes, with tests for the new behavior.
3. `dotnet list package --vulnerable --include-transitive` reports nothing.
4. Never delete, skip or weaken a test to make it pass.
5. State what changed, any assumption made and anything not verified.
