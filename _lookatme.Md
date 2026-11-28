# DocumentBarcodeScanner

## Session start

Before making changes, read `/activity/STATUS.md` and the latest entries in `/activity/`. Use them to establish the current project state, completed work, outstanding issues, and the next concrete step.

## Engineering rules

- Keep source files preferably within 15–20 KB; 25 KB is a hard limit. Split large files into cohesive, single-purpose units.
- Keep nesting to a maximum of two levels.
- Extract nested blocks longer than five lines into clearly named functions.
- Prefer small, single-purpose named functions; use named functions instead of simple arrow functions where practical.
- Prefer immutable data and pure functions.
- Use no more than four function parameters. For more, introduce a clearly named options or parameters type.
- Declare explicit types for every parameter.
- Declare explicit return types for all exported functions.
- Prefer early returns to deeply nested control flow.
- Choose names that make intent obvious.
- Remove dead code rather than leaving unused implementations behind.
- Do not perform side effects in constructors or property getters.
- Avoid `null`; use appropriate result/option patterns or carefully designed nullable reference types.
- Keep public APIs small, intentional, and stable.
- Comments must explain why a decision exists, never restate what the code does.
- Aim for 100% test coverage of logic, including meaningful edge cases.
- Give tests clear names that describe the behaviour and expected result.

## Change, logging, and verification workflow

1. Inspect the existing implementation and tests before changing code.
2. Make the smallest cohesive change that solves the identified problem.
3. Add or update tests for changed behaviour and meaningful edge cases.
4. Run relevant tests and build checks after each code change; record exact commands and results.
5. Commit and push every completed change directly to `main`.
6. Log every action and its reason in `/activity/`, including files changed, verification, commit, and next step.
7. Update `/activity/STATUS.md` so the next session can resume without repeating discovery or completed work.
8. Never claim tests passed unless they were actually run successfully.
9. Do not add or enable CI workflows unless explicitly requested.
