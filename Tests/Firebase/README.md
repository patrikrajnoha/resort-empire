# Firestore emulator checks

Run only against a local Firestore emulator, with this repository's `firestore.rules` and demo project ID `demo-scrum77`. No Firebase credentials are needed. For example, with the official Firestore emulator JAR downloaded separately:

```powershell
java -jar <path-to-firestore-emulator.jar> --host 127.0.0.1 --port 8181 --project_id demo-scrum77 --rules firestore.rules --single_project_mode true
```

In a second terminal at the repository root, using PowerShell 7.5 or later:

```powershell
./Tests/Firebase/cloud-emulator-tests.ps1
```

The test uses synthetic anonymous JWTs and test documents in the emulator. It verifies that two concurrent conditional writes based on one document version cannot both succeed, and that slots 2 and 3 remain unchanged. It does **not** run the Unity Firebase SDK or prove the client's transaction, outbox, network recovery or restore workflow. Run those separately using isolated Unity installations and emulator-backed Auth/Firestore.

Stop the emulator when finished. Do not point tests at a real Firebase project or production data.

## Unity Firebase SDK PlayMode integration

The opt-in `FirebaseEmulatorIntegrationTests` uses two named demo Firebase apps and two Auth emulator sessions for the same synthetic user in one Unity process. Each client has separate local save files and outbox. The test synchronizes canonical gameplay saves using the production cloud outbox transaction method. Two loopback-only proxies can interrupt either client's connection to the Firestore emulator. It never uses the production default Firebase app or actual player save folder.

Run the Firebase Auth emulator on `127.0.0.1:9199` and Firestore on `127.0.0.1:8181`, both with project ID `demo-scrum77` and the repository rules. In a separate Unity project copy, disable normal Firebase startup in the copy and set its product name to `ResortEmpireSCRUM77IsolatedTests`. Set `RESORT_FIREBASE_EMULATOR_TESTS=1` only for that Unity process, then run `FirebaseEmulatorIntegrationTests` with the Unity PlayMode Test Runner. Without the environment variable the test is skipped, and it rejects a non-isolated product name.

The test calls the outbox transaction method directly for the concurrent writes, verifies that a pending conflict blocks actual restore, scans the saved offline wave through the production scanner, and drives the normal tracking scheduler after reconnecting. It does not exercise authentication service startup, two separate Unity processes, or the interactive restore UI. Those paths require separate end-to-end checks.
