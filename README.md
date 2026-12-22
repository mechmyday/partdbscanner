# <img src="docs/icon.png" width="40" alt=""> Part-DB scanner for the Honeywell Dolphin 99EX

A native Windows Mobile app (C#, .NET Compact Framework 3.5) that looks up parts
in Part-DB by barcode and counts, adds or takes stock through the REST API.

<table>
<tr>
<td><img src="docs/part-found.png" width="220" alt="Main screen: the part NE555P timer in Drawer 4 with quantity 40, the buttons Count, Add and Take, and a list of its three lots"></td>
<td><img src="docs/saved.png" width="220" alt="Main screen after Add: a green card says Saved, and the quantity is now 65"></td>
<td><img src="docs/add-part.png" width="220" alt="Question: EX-1002-BK, quantity 100, is not in Part-DB. Add it? Yes or No"></td>
</tr>
<tr>
<td>A part and its lots</td>
<td>After <b>Add</b></td>
<td>A supplier label that is not in Part-DB</td>
</tr>
<tr>
<td><img src="docs/create-part.png" width="220" alt="Create part: category Connectors, location Drawer 2 and amount 100"></td>
<td><img src="docs/choose-location.png" width="220" alt="Choosing a location: the drawers of Cabinet 1, with Drawer 2 marked"></td>
<td><img src="docs/refused.png" width="220" alt="Create part after a refusal: the location is full, and a red card asks to choose another one"></td>
</tr>
<tr>
<td>Create part</td>
<td>Choosing a location</td>
<td>Part-DB refused the location</td>
</tr>
</table>

Taken on a PC with made-up data, without Windows Mobile's title and menu bars.

## Set up Part-DB

1. Give your user the API permissions (Miscellaneous > API) and permission to edit parts.
2. Create an API token with the **Edit** scope in your user settings.

## Install on the Dolphin

Build the program first (see [Build](#build)).

1. Make a folder on a microSD card, for example `PartDbScanner`, and copy both files from `bin` into it:
   `PartDbScanner.exe` and `roots.pem`.
2. On the Dolphin, open the folder in File Explorer and start `PartDbScanner`.
   If it says that a newer .NET Compact Framework is needed, copy over and run
   `netcf\NETCFv35.wm.armv4i.cab` first.
3. Set the correct date, time and time zone on the Dolphin. Certificates are refused if the date is wrong.
4. Give it the server address and token with a setup code (below), or with `settings.txt`.
5. Choose Menu > Test connection. It also shows how long the secure connection took to set up.

### Setup code

`tools\out\SetupCode.exe` (made by `build.ps1`) runs on the PC. Enter the Part-DB address
(without `/api`; include the port or subfolder if there is one) and paste the API token.
It shows a QR code: scan it on the Dolphin's main screen and tap **Yes**. The app saves both
and tests the connection. A setup code also works when scanned into a field of Settings.

- The QR code holds the token: close the window afterwards, and do not print or photograph it.
- SetupCode.exe saves nothing and sends nothing. Do not make setup codes on QR websites.
- The code is one line, `PARTDB-SETUP <address> <token>`, so other QR makers would work too.

### settings.txt

Instead, create `settings.txt` next to the program on the PC, then copy it over:

    url=https://parts.example.com
    token=tcp_...

Notepad may save it as `settings.txt.txt`; choose "All files" when saving. The app reads it when it starts.

The token is stored as plain text, so delete it in Part-DB if the device is lost.

## Set up the scanner

The app takes scans from ScanWedge, the Honeywell tool that types the barcode
into the current field. In the ScanWedge settings:

- turn ScanWedge on
- add a carriage return (Enter) as the suffix
- turn on QR Code and Data Matrix (first number `1` under Symbologies). If ScanWedge beeps
  after about 5 seconds but types nothing, they are probably off.
- set SendMode to `2`, "Virtual Key (safe)". The default, `0`, holds a virtual Shift for capitals
  and sometimes misses it, so `K` arrives as `k`.
- for SendMode `0` only, add three keys to VKMapping, or DigiKey and Mouser labels cannot be read.
  That mode drops characters that are not in this table, so the labels' fields run together:

  | Key | Value | Types |
  |---|---|---|
  | `29` | `220,1,0` | `\|` |
  | `30` | `192,1,0` | `~` |
  | `4` | `54,1,0` | `^` |

The settings are in `\Honeywell\Scanwedge.exm` on the Dolphin. Restart ScanWedge after changing them.

## Use

| Scan | Shows |
|---|---|
| Part-DB lot label | that lot |
| Part-DB part label | all lots of the part |
| Part-DB location label | all lots stored there |
| DigiKey, Mouser or LCSC label | parts with that part number, and fills in the quantity |
| a lot's own barcode, an IPN or manufacturer part number | the matching lots |
| typed text | parts whose name contains it |

If a supplier label's part is not in Part-DB, you are asked whether to add it. Tap **Yes**, or just scan
the next label to leave it out. After **No**, **Menu > Create part** still adds it. Pick a category and
a location (or scan a location label), check the amount, then tap **Create**. The new part gets the
part number from the label and one lot; add the rest, such as its description, in Part-DB.
This needs permission to create parts.

If Part-DB refuses the category or location, for example because the location is full or marked as not
for parts, nothing is created. The screen comes back with the reason and everything you entered:
choose or scan another one and tap **Create** again.

Categories and locations are chosen one level at a time: tap an entry to open or mark it, **Up** to go back.
**Choose** takes the path shown at the top, so a level can be chosen as well as opened.

The arrow keys work too. Up and Down move through lots, entries, or the fields of Create part; Enter or Right
opens what is marked, Left goes back, and Enter chooses an entry with none below it. Nothing is saved by a key.

The lists of categories and locations are kept on the Dolphin for a day (see
[What is kept](#what-is-kept-on-the-dolphin)). If a new one is missing, choose **Menu > Refresh lists**.

Enter the amount, then tap **Count** (set the amount), **Add** or **Take**.
Enter never saves, so you can scan the next label from either field.

The card at the top is blue while the app works, green when something was saved or a test succeeded, and red for an error.
Drag a list to scroll it.

## HTTPS

Windows Mobile's own HTTPS is too old for current servers, so the app brings its own
TLS 1.2 (BouncyCastle 1.9.0). It checks the server's certificate: the chain up to a
root in `roots.pem`, the host name, and the dates.

- `roots.pem` holds Let's Encrypt's roots, so certificate renewals need no change here.
  If you change to another issuer, add its root certificate (PEM) to that file.
- Use the server's name in the address, not its IP address. The Dolphin must be able
  to resolve that name on your Wi-Fi.
- The server must offer TLS 1.2. A server set to TLS 1.3 only will not work.
- Revoked certificates are not detected.
- To connect faster, later connections continue the TLS session of an earlier one if the server
  allows it (Apache needs `SSLSessionCache` for that). This only happens with a server whose
  certificate was fully checked since the app started, and never after that certificate expires.
  `log.txt` then says "session resumed".
- An open connection is used again for 3.5 seconds, or for a little less than the server's
  keep-alive time if it announces one, up to 30 seconds. Raising Apache's `KeepAliveTimeout`
  from 5 to 30 saves many new connections.
- BouncyCastle 1.x gets no more security fixes, so prefer to use this on your own network.

`http://` addresses still work, but send the token unencrypted.

## What is kept on the Dolphin

- `list-categories.txt` and `list-storage_locations.txt`, next to the program, hold the choices for
  Create part, so that it opens without waiting. They are loaded again after 24 hours, with
  **Menu > Refresh lists**, when you look up a location that is not in them, and when a chosen
  category or location no longer exists in Part-DB. They belong to one server address, do not contain the token, and can be deleted.
- Stock is never kept: every scan, Count, Add and Take reads the current amount from the server.
- The TLS session is kept in memory only, until the app closes.

At start the app connects once in the background, without sending the token, to make the first scan faster.

## If something goes wrong

The app always writes `log.txt` next to the program (Menu > Where is the log?). It records
scans, requests, replies and full error details, which makes it the best thing to send
with a bug report. Repeat the problem, close the app, then copy the file from the card.

- Your API token is never written to it. Your server's address, scanned codes and stock
  changes are, so look through it before posting it publicly.
- It stays small: past 256 KB it becomes `log-old.txt` and a new one starts.

## Limits

- Part-DB's REST API has no add or withdraw call. The app reads the amount, then
  writes the new one, so two people changing the same lot in the same second can
  overwrite each other. Changes appear in Part-DB's log as edits with a
  "Dolphin ..." comment, not as stock withdrawals.
- It needs a connection; there is no offline queue.
- It creates parts only from supplier labels, and lots only along with a new part.

## Build

On Windows with the .NET Framework 3.5 feature turned on (Visual Studio is not needed):

    powershell -ExecutionPolicy Bypass -File get-netcf.ps1
    powershell -ExecutionPolicy Bypass -File build.ps1

The first script is needed once. It downloads Microsoft's Compact Framework 3.5 into
`netcf\`. The second builds `bin\` and runs the tests on the PC against a fake Part-DB.

BouncyCastle is compiled into `PartDbScanner.exe`, so there is no DLL to install.
`lib\bouncycastle-src.zip` is the official 1.9.0 source with the small patches in
`lib\build-bc.ps1`. Its license is in `lib\BouncyCastle-License.html`.

## Copy to the Dolphin over USB

With the Dolphin connected in Windows Mobile Device Center (WMDC), close the app on it, then:

    powershell -ExecutionPolicy Bypass -File deploy.ps1

It builds, tests, copies the program and `roots.pem` to `\My Documents`, and reads them back
to check. `settings.txt` on the device is left alone. Options: `-NoBuild`, `-Folder "\Storage Card"`,
and `-GetLog`, which only fetches the log to `bin\device-log.txt`.

WMDC is no longer offered by Microsoft. On Windows 11 it worked like this:

1. Get `drvupdate-amd64.exe` from a hardware vendor's site. Check that it is signed by Microsoft
   (SHA1 `9CD5409D3ECF569B61BEAC788215FF3711C0F6FC`), then run it.
2. Set the services `RapiMgr` and `WcesComm` to log on as Local System, and set the DWORD
   `SvcHostSplitDisable` = 1 under each one's key in `HKLM\SYSTEM\CurrentControlSet\Services`.
3. Restart the PC and plug the Dolphin in again. Choose "Connect without setting up your device".

## Start ScanWedge by itself, and open the app with a button

`setup-device.ps1` sets this up over USB, after `build.ps1` and `deploy.ps1`:

    powershell -ExecutionPolicy Bypass -File setup-device.ps1 -WhatIf

| Command | Does |
|---|---|
| `setup-device.ps1` | adds the Start menu shortcut, and starts ScanWedge when the Dolphin starts |
| `-ListButtons` | lists the buttons and what they do now |
| `-Button Left -Force` | also opens the app with that button, and starts HotKeys when the Dolphin starts |
| `-Undo` | puts back everything the script changed, from `bin\device-undo.json` |

Add `-WhatIf` to only see what would change. Without `-Force`, it stops before replacing a button's
assignment or a different shortcut. Restart the Dolphin afterwards.

- The buttons are F1 to F4 and the two side buttons, Left and Right. The side buttons scan by
  default; one that opens the app no longer does. The SCAN key is not in the list and keeps scanning.
- According to Honeywell's manual, button assignments work only while HotKeys (Start > Power Tools) runs.
## Status

Runs on a Dolphin 99EX and looks up parts on a real Part-DB server. Creating a part, Add and Take work there too; Count is tested only against the fake server so far.
