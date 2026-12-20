# WinDrop

A Windows 11 tray app for receiving photos on a trusted home network. The x64 releases include .NET 10.

## Installation

Exit any running copy via the WinDrop tray menu after saving any photos you want to keep. Run the Setup executable for a per-user installation with a Start menu shortcut, or extract the portable ZIP and launch WinDrop.exe. Right-click the tray icon to pair your phone. The installer preserves your pairing key. To uninstall use Windows Settings → Apps → Installed apps.

## Send a photo

1. Run WinDrop.exe. Right-click the WinDrop tray icon and open **Pair iPhone**. If Windows Firewall asks, allow it on private networks only.
2. Connect the iPhone to the same home Wi-Fi. Scan the QR code with Camera and open the page in Safari.
3. Tap **Choose photos** and select a photo. Click the Windows notification to preview and copy that photo to the clipboard. Use Left and Right to browse in arrival order. Navigation wraps and leaves the clipboard unchanged. Use **Save** (Ctrl+S) to choose where to save or **Copy** (Ctrl+C) to put the image on the clipboard.
4. Optional — enable **Start in tray when I sign in**. The tray menu shows the listening address and last transfer time. Use **Recent photos** to reopen a photo or clear the list.

The preview resizes to match each photo when you open, browse or rotate it. Maximize the window to keep the same frame while browsing. Narrow windows use icon buttons with tooltips.

Use **+** and **−** or the scroll wheel to zoom. Drag with the middle or right mouse button to pan. Click the percentage or press **1** for actual size. Click **Fit** or press **0** to fit the photo to the window. Zoom never changes the saved or copied image.

Draw with the left mouse button. Click **Marker** to choose one of 32 colors. The curved arrows rotate the picture 90° left or right. The **Undo** button or **Ctrl+Z** undoes the last stroke or rotation. Edits stay in memory while you browse. Copy includes the edits, and Save writes an edited photo as PNG or preserves the original bytes for an untouched photo.

Choose **Crop** (C), drag a rectangle, then drag inside it to move it or outside to draw another. Click the floating **Crop** button or press Enter. Esc cancels the selection. Ctrl+Z restores the previous image.

The title shows the name sent by the phone. If your Shortcut predates filename support, reinstall the version from the pairing page. A timestamped name appears when no name is provided.

## Add Share → Send to PC

Expand **Set up Send to PC** on the phone. Tap **Copy private link**, then **Download Shortcut** on the WinDrop phone page. Open **Send to PC.shortcut** from Safari Downloads. Paste the link during setup and add the shortcut. Allow local network access on first use. The generic workflow in Shortcut/build.py was signed through Shortcuty. Your private URL is added only on the phone.

### Multiple PCs

Each PC has its own private upload URL. Rename the first shortcut (for example, Send to Home PC). Join the Wi-Fi network of the second PC, scan its pairing QR, then install a second copy using its own link. Give it a distinct name and choose the shortcut matching your current network. Installing WinDrop on a different network does not provide remote access.

### Manual fallback

1. On the phone page expand **Set up Send to PC** and copy the full private upload link. This differs from the Safari address.
2. In Shortcuts create **Send to PC**. Enable **Show in Share Sheet** in Details. Set the accepted input to Images.
3. Add **Repeat with Each** with **Shortcut Input**. Inside the repeat block add **Get Contents of URL**. Replace its URL with the copied link. Expand the action, set Method to **POST**, Request Body to **File**, and the file variable to **Repeat Item**.
4. Save. Open Photos, select pictures, choose Share → Send to PC and allow access when prompted. Check the PC for confirmation.

## Privacy and limitations

- HTTP sends the photo and secret in cleartext. Use a trusted private network only. Do not forward the port. Anyone with the link on your subnet can upload. **Replace pairing code…** revokes the old link for new requests. Update your shortcut after a reset or a PC IP address change.
- WinDrop checks Windows network categories every five seconds. It pauses if any connected network is public or domain-managed. It uses the first eligible private IPv4 adapter with a gateway. Guest Wi-Fi isolation, VPNs or firewalls may prevent access. A router DHCP reservation can keep the address stable.
- The receiver accepts raw POST bodies up to 64 MiB each and checks file signatures for JPEG, PNG, GIF, WebP, HEIC, HEIF and AVIF. WinDrop holds up to 40 photos or 256 MiB of uploads in RAM. While the preview is open it also caches up to eight decoded photos (384 MiB total cache) and preloads adjacent images. This limit excludes the displayed photo and temporary decoding buffers. Closing the preview (X or Esc) removes only the displayed photo from WinDrop. Other photos stay in Recent photos until cleared or you exit. Windows retains its separate clipboard copy. When full, WinDrop rejects new uploads until you clear the list. Only Save writes a photo file. Preview and Copy use Windows codecs, up to 64 megapixels. If decoding fails, you can still save the original. iOS may convert images before sending. Live Photo motion and videos are unsupported.
- To remove, disable automatic startup, exit from the tray, and remove the app files. The private link key is stored under %LOCALAPPDATA%\WinDrop.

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







