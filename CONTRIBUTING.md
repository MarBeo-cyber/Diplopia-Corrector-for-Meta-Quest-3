# Contributing to DilopiaCorrector

Thank you for helping make vision correction more accessible through open-source XR technology.

## Code Style

- C# files: PascalCase for types, camelCase for fields, _prefixedCamelCase for private serialized fields
- HLSL shaders: _PascalCase for properties, camelCase for local variables
- XML doc comments on all public methods and classes
- Regions only for long files (>200 lines) to separate logical sections

## Commit Convention

```
feat: add gaze-contingent correction mode
fix: correct UV rotation pivot point in BinocularCorrection shader
docs: add ophthalmologist review section to README
test: add calibration offset accuracy unit tests
refactor: extract fusion monitor into separate component
```

## Pull Request Process

1. Open an issue first to discuss significant changes
2. Write or update tests for any new behaviour
3. Update README.md if you add/change features
4. Ensure the project builds cleanly on Android (Quest 3)
5. Add your name to CONTRIBUTORS.md

## Clinical Feedback

If you are a medical professional (ophthalmologist, orthoptist, optometrist) or a patient with diplopia who has tested the app, please open a **Clinical Feedback** issue with the template provided. This is the most valuable contribution you can make.

## Code of Conduct

Be kind, inclusive, and constructive. Medical accessibility tools benefit from diverse perspectives.
