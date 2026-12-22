# Open tasks

## Testing on the Dolphin

- [ ] Scan a Part-DB lot label.
- [ ] Count on a test lot; check the amount in Part-DB; send `log.txt`. (Add and Take work.)

## Later

- [ ] Faster scans after a pause: connections are only kept 3.5 s, and a new secure
  connection takes 0.5 to 2.8 s on the Dolphin. Keep them longer, or add TLS session resumption.
- [ ] Set a version number, so that `log.txt` shows which build is running (now 0.0.0.0).
- [ ] Choose a license for the app's own code.
- [ ] Push to GitHub: install Git, set name and email, run `git rebase --root --reset-author`
  to put your name on all commits, add the remote, push.
- [ ] Only if ScanWedge keeps causing trouble: open the scanner directly with Honeywell's
  Dolphin SDK (not on this PC; could not be tested without the device).
