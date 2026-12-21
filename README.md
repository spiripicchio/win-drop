# WinDrop

Send photos from your iPhone to a Windows 11 PC over your local network. Open the transfer page in Safari or use **Share → Send to PC** in Photos. WinDrop runs in the system tray and keeps incoming photos in memory. Only **Save** writes a photo file.

[Download WinDrop from GitHub Releases](https://github.com/spiripicchio/win-drop/releases). Choose the x64 installer or the portable ZIP. Both include .NET 10.

## What changed in 1.1.0

- Transfers use HTTPS. First-time setup includes installing and verifying a certificate on your iPhone.
- Each pairing gets a separate private link. Revoke a lost phone’s link from **Paired phones**.
- **Office access** lets you approve a Public or domain network for one hour without changing Windows network settings.

## Installation and upgrades

Save any photos you need and exit WinDrop before upgrading. Run Setup for a per-user installation with a Start menu shortcut, or extract the portable ZIP and launch WinDrop.exe.

**Upgrading from 1.0.x** — Stop using old HTTP shortcuts immediately. They can still send unencrypted photos even though WinDrop 1.1 rejects HTTP. Replace them with HTTPS shortcuts after pairing.

## Pair your iPhone and send a photo

1. Connect both devices to the same local IPv4 subnet. Right-click the tray icon. Windows Private networks work by default. On an approved Public or domain network, choose **Office access → Allow for 1 hour** for the correct adapter and confirm. You can stop access early from that menu. Get IT approval before using this feature or installing certificates at work.
2. Choose **Export iPhone certificate…**. Send the public .cer to your phone through an independently trusted channel. Compare the full SHA-256 fingerprint with the PC before trusting it. Install the profile and [enable full trust](https://support.apple.com/en-us/102390) in Settings → General → About → Certificate Trust Settings. This changes trust across iOS. Never bypass certificate errors. Remove unused profiles from Settings → General → VPN & Device Management.
3. Open **Pair iPhone**, scan the private QR code with Camera and open in Safari. Each code works once within five minutes. Reopening the submenu replaces the code. Check the phone ID against **Paired phones**.
4. Tap **Choose photos** and select a photo. Click the Windows notification to preview and copy that photo to the clipboard. Use Left and Right to browse in arrival order. Navigation wraps and leaves the clipboard unchanged. Use **Save** (Ctrl+S) to choose where to save or **Copy** (Ctrl+C) to put the image on the clipboard.
5. Optional — enable **Start in tray when I sign in**. The tray menu shows the listening address and last transfer time. Use **Recent photos** to reopen a photo or clear the list.

## Preview and edit

The preview resizes to match each photo when you open, browse or rotate it. Maximize the window to keep the same frame while browsing. Narrow windows use icon buttons with tooltips.

Use **+** and **−** or the scroll wheel to zoom. Drag with the middle or right mouse button to pan. Click the percentage or press **1** for actual size. Click **Fit** or press **0** to fit the photo to the window. Zoom never changes the saved or copied image.

Draw with the left mouse button. Click **Marker** to choose one of 32 colors. The curved arrows rotate the picture 90° left or right. The **Undo** button or **Ctrl+Z** undoes the last stroke or rotation. Edits stay in memory while you browse. Copy includes the edits, and Save writes an edited photo as PNG or preserves the original bytes for an untouched photo.

Choose **Crop** (C), drag a rectangle, then drag inside it to move it or outside to draw another. Click the floating **Crop** button or press Enter. Esc cancels the selection. Ctrl+Z restores the previous image.

The title shows the name sent by the phone. If your Shortcut predates filename support, reinstall the version from the pairing page. A timestamped name appears when no name is provided.

## Add Share → Send to PC

Expand **Set up Send to PC** on the phone. Tap **Copy private link**, then **Download Shortcut** on the WinDrop phone page. Open **Send to PC.shortcut** from Safari Downloads. Paste the link during setup and add the shortcut. Allow local network access on first use. The generic workflow in Shortcut/build.py was signed through Shortcuty. Your private URL is added only on the phone.

### Multiple PCs

Each PC has its own private upload URL. Rename the first shortcut (for example, Send to Home PC). Join the Wi-Fi network of the second PC, trust its verified certificate, scan its pairing QR, then install a second copy using its own link. Give it a distinct name and choose the shortcut matching your current network. Installing WinDrop on a different network does not provide remote access.

### Manual fallback

1. On the phone page expand **Set up Send to PC** and copy the full private upload link. This differs from the Safari address.
2. In Shortcuts create **Send to PC**. Enable **Show in Share Sheet** in Details. Set the accepted input to Images.
3. Add **Repeat with Each** with **Shortcut Input**. Inside the repeat block add **Get Contents of URL**. Replace its URL with the copied link. Expand the action, set Method to **POST**, Request Body to **File**, and the file variable to **Repeat Item**.
4. Save. Open Photos, select pictures, choose Share → Send to PC and allow access when prompted. Check the PC for confirmation.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| **Pair iPhone** is grayed out | Open **Why is pairing paused?** in the tray menu. A Wi-Fi login does not determine the Windows network category. If the network is Public or domain-managed, use **Office access** with permission. |
| Safari cannot reach the PC | Check that the phone and PC are on the same subnet and that office access is still active. Ask IT whether the network allows direct connections to the PC on TCP 49371. |
| Safari shows a certificate warning | Stop and check the PC address and certificate fingerprint. If the address or certificate changed, repeat the certificate setup. |
| The QR code expired or the link was revoked | Reopen **Pair iPhone** and scan the new code. After revocation, replace the private link in your Shortcut. |

## Privacy and limitations

- HTTPS uses a local certificate for each PC address. WinDrop discards the issuer signing key after generating the server certificate. If the address changes or the certificate expires (about one year), export and verify the new certificate and reopen pairing. Replace shortcuts when the URL changes. A DHCP reservation helps keep addresses stable.
- Safari remembers a pairing credential when storage is available. Anyone with the private upload link can use that credential from an allowed subnet. Do not share it. Use **Paired phones** to revoke a credential or all credentials. The one-hour office permission is separate from persistent pairing.
- WinDrop checks Wi-Fi and Ethernet profiles every five seconds and requires a private-range IPv4 address. Office approval is specific to the selected connection and ends on timeout, a detected disconnect or app exit. WinDrop does not change Windows profiles or firewall rules. Guest isolation, different subnets and firewall policy may block TCP 49371. Do not forward this port.
- The receiver accepts raw POST bodies up to 64 MiB each and checks file signatures for JPEG, PNG, GIF, WebP, HEIC, HEIF and AVIF. WinDrop holds up to 40 photos or 256 MiB of uploads in RAM. While the preview is open it also caches up to eight decoded photos (384 MiB total cache) and preloads adjacent images. This limit excludes the displayed photo and temporary decoding buffers. Closing the preview (X or Esc) removes only the displayed photo from WinDrop. Other photos stay in Recent photos until cleared or you exit. Windows retains its separate clipboard copy. When full, WinDrop rejects new uploads until you clear the list. Only Save writes a photo file. Preview and Copy use Windows codecs, up to 64 megapixels. If decoding fails, you can still save the original. iOS may convert images before sending. Live Photo motion and videos are unsupported.
- Exit WinDrop and uninstall via Windows Settings → Apps → Installed apps, or remove the portable files. Pairing hashes and Windows user-protected certificate data remain under %LOCALAPPDATA%\WinDrop. Remove that directory after exiting to reset all pairings and certificates.

## Development

**This project is developed with the help of an AI.**

Run these commands from the repository root with the .NET 10 SDK.

```powershell
dotnet build WinDrop.slnx
dotnet run --project Tests
dotnet publish WinDrop -c Release
```

Build both x64 packages with PowerShell 7 using `./installer/Build.ps1`. The script uses the .NET 10 SDK and a project-local copy of Inno Setup downloaded from NuGet.

For a framework-dependent build, run WinDrop\bin\Release\net10.0-windows10.0.19041.0\publish\WinDrop.exe. Keep its companion files together. QR codes use [QRCoder](https://github.com/codebude/QRCoder).
