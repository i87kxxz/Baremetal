# secrets/

Delivery sink for generated passwords and short-lived provisioning secrets.

- This directory is gitignored except for this README and `.gitkeep`.
- Never commit real passwords, unattend files with credentials, or product keys.
- Engine writes here at runtime; prefer logical destinations such as `provisioning-media`.
