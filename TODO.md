# Open tasks

## Testing on the Dolphin

- [ ] Scan a Part-DB lot label.
- [ ] Count on a test lot; check the amount in Part-DB; send `log.txt`. (Add, Take and Create part work.)

## Later

- [ ] Faster scans: on the Dolphin a new secure connection still takes 0.3 to 0.5 s, and nearly every scan
  needs one. The app can continue TLS sessions and keep connections longer, but the server has to allow it:
  Apache's `SSLSessionCache` and a longer `KeepAliveTimeout`. `log.txt` says "session resumed" when it works.
- [ ] Set a version number, so that `log.txt` shows which build is running (now 0.0.0.0).
- [ ] Put a name on future commits: set `user.name` and `user.email`. They say "PartDbScanner" now.
  Leave the old commits as they are; changing them would break the history on GitHub.
- [ ] Only if ScanWedge keeps causing trouble: open the scanner directly with Honeywell's
  Dolphin SDK (not on this PC; could not be tested without the device).
