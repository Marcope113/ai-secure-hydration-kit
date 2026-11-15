# Academy OVA architecture (development)

The Academy maintains one **shared Kali attacker VM** (`AISecure-Kali-Shared`) and one target VM per lab. Only one lab can be active at a time. A lab switch must stop both guests before changing internal networks. Never delete student disks as part of a lab switch.

The catalog is `images/academy-images.json`. Each image has an immutable semantic version, file name, HTTPS publication URL and a publisher-verified SHA-256. URL and checksum fields are intentionally null until the Academy publishes real, tested OVAs. **Do not invent or trust an image without these values.**

The new `AcademyImageManager` provides SHA-256-verified local cache lookup, non-destructive VirtualBox import, and isolated-network configuration. It does not yet implement remote downloads, migrations, snapshot management, VM readiness checks or the Avalonia Deploy Lab wiring. The existing Deploy Lab button still uses the legacy Kali 7z and Debian netinst pipeline. **Do not claim OVA deployment works end to end yet.**

Image build requirements:
- Kali: desktop, VirtualBox guest integration, clipboard client, fixed Academy baseline, verified tool inventory.
- Debian target: headless, SSH access from Kali, guest utilities, deliberately vulnerable exercises and documented reset state.
- Both: tested internal networking, no bridged exposure, no embedded production secrets, snapshots after successful import.

Acceptance tests before switching the UI:
1. First deploy imports the Kali OVA exactly once and imports the Linux PrivEsc target.
2. Repeated deploy uses the same registered Kali and cached OVA, with no network download.
3. A second lab reuses Kali but imports only its target, and switches networks only with VMs powered off.
4. Missing or mismatched checksums stop deployment without changing VM state.
5. Guest readiness is validated independently from VM power state.
6. Lab reset restores a known snapshot without deleting the shared attacker.
