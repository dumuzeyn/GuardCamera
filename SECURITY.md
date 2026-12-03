# Security policy

This is an early preview, not a security-audited release. Do not deploy it to customers yet.

## Current controls

- HTTPS only for cloud HTTP requests, platform certificate verification, TLS 1.2.
- API destinations restricted to Guarding Vision domain boundaries. HTTP redirects are refused, including redirects to other hosts.
- Account sessions are not persisted. From 0.2.1 account/password persistence is opt-in and occurs only after successful login. The v2 file protects login, password and region with AES-256-CBC and an independent HMAC-SHA-256 key. Fresh keys are wrapped with DPAPI CurrentUser. The file has a restricted user/SYSTEM ACL and no stale backup copies. The v1 DPAPI file migrates on read. Automatic sign-in depends on the local startup preference. Unchecking remember or pressing Forget removes the saved login. Passwords are excluded from settings exports, video-worker messages, frame URLs and diagnostics. From 0.1.5 device codes use a separate DPAPI store scoped by cloud/account/device. Credentials are entered in the client, never supplied to GitHub or the author.
- Local settings use Windows DPAPI scoped to the current Windows user. Atomic replacement retains a previous settings file.
- Portable settings backups use PBKDF2-HMAC-SHA256, 600,000 iterations, random salt and IV, AES-256-CBC followed by HMAC-SHA256 (encrypt then MAC). A MAC is verified before decryption. Backups exclude passwords, sessions and device verification codes.
- Imported backups cannot select or replace the executable/native-library path. The existing device identity is retained.
- Native libraries are optional and not distributed in source or standalone preview builds. A local development runtime may be extracted from a vendor installer and remains excluded from Git. The current working directory and PATH are excluded from native DLL lookup. A user selecting a DLL directory is trusting code from that directory.
- Native video runs in a separate process with bounded command deadlines. A stalled or crashed engine can be terminated without calling native finalizers on the account/UI thread. This is crash isolation, not a security sandbox: the worker runs as the same Windows user.
- Worker requests travel over redirected anonymous pipes, not command-line arguments or request files. Parent diagnostics contain only stages and numeric codes. SDK log4cxx appenders are disabled by the supplied properties file; native behavior still requires independent review.
- The 0.1.4 NetStream worker receives a per-play token batch, device key and rendering metadata; the account session and password remain outside that worker. The private native ABI is restricted to one checked NetStream SHA-256. This is an interoperability guard, not a vendor authenticity or security certification.
- No telemetry, analytics, automatic updates, remote deletions, device unbinding, firmware changes or cloud sharing changes. The opt-in 0.2.0 frame publisher has a loopback-only HTTP listener with a random session path; it closes when playback/publication stops.
- Snapshot export is explicit and creates an unencrypted JPEG in a user-selected location. This is intentionally disclosed in the save dialog.
- Archive export writes video, frame timestamps and diagnostics to the selected local directory. Archive traces contain the requested time range, channel number, stages and numeric status codes. Exported video files are unencrypted.

## Limits and release blockers

From 0.1.6 encrypted-device codes are checked against the independent cloud
verifier before saving or starting playback. The vendor-compatible double MD5
is a compatibility check, not a password-storage scheme or confidentiality
control. Neither the code nor its verifier is included in diagnostics. From
0.4.2, when the cloud omits the verifier, the code can be stored and passed to
the SDK with encryption enabled. A malformed verifier or mismatch still fails.

- The HTTP adapter uses an undocumented interface. Live video, archive playback and export have been tested with the pinned video component on a compatible setup. Compatibility can vary by recorder or region. The adapter sends the password representation required by the legacy service over HTTPS. This representation is a credential equivalent.
- The optional third-party SDK can make its own network connections, write logs, have different TLS behavior, and contain vulnerabilities. The HTTP client's restrictions do not cover that native SDK. Its binaries, network behavior and distribution terms need a separate review. Older client libraries are not a production security baseline.
- DPAPI does not protect against malicious software running as the same Windows user, administrators, or an already compromised computer. DPAPI data can become inaccessible after losing the Windows profile. Keep a portable encrypted backup and protect its passphrase.
- Cloud data retention, account recovery, region availability, camera firmware and recorder storage remain controlled by the service/device operator. The application cannot guarantee those systems against data loss.
- Build/release signing, validated update signatures, dependency/SBOM review, auth/2FA tests, live-stream security verification, independent security assessment and recovery testing must precede a public end-user release.
- This project is not a clean-room reimplementation: the initial authoring session examined protocol-related parts of a legally downloaded APK. No extracted source or binaries are included. Whether the method/use/distribution is permissible depends on applicable law and agreements; MIT licensing of this project's own source does not resolve third-party rights.

## Reporting

Do not open a public issue containing credentials, account identifiers, device serials, video, tokens, verification codes, or exploit details. Use GitHub private vulnerability reporting if enabled; otherwise contact the repository owner privately first. Do not test against accounts or cameras you do not control.
