# Photos in the savegames (Savegame Editor > Photos)

Code: `ForzaStudio/SavePhotos.cs` (reader + page), hooked into `SaveGameForm.cs` (one tab). Added 2026-12-25.

## Where the games keep them (Xenia profile `content\<XUID>\<title id>\00000001\`)

| Game | Folder | Files | Format |
|---|---|---|---|
| FM2 `4D5307EA` | `SavedPhotos\<n>\` (also `temp`) | `photo`, `metadata` | photo = plain JPEG 1280x720; metadata = plain (track, car, date as text) |
| FM3 `4D53084D` | not seen yet | | |
| FM4 `4D530910` | `photo\vs<n>\` | `image@<date><gamertag>`, `thumb`, `metadata`; `photo\DatabaseReservedName4001` | image = container below, JPEG 1280x720 inside; thumb = plain JPEG 416x240; metadata = container (52 bytes: ids, gamertag, date); the index opens with the **garage** key |
| FH1 `4D5309C9` | `photo\<name>\` | `image@<date><gamertag>`, `thumb`, `metadata` | as FM4; thumb = plain JPEG 416x240. The one photo seen (2026-12-31) is black in the file itself: every pixel of the thumb is 0, the image has the size of an all-black 1280x720 JPEG. It was saved black in Xenia, the reader is not the cause |
| FH2 | not seen yet | | |

## The container

The profile's, without the `cmss` header: `signature | u32 size ^ IV words | IV (16) | AES-128-CBC body`, signature =
HMAC-SHA1 (20 bytes, FM2/FM3) or HMAC-SHA256 (32 bytes, FM4/FH) over everything after it. Keys are mixed with the profile
id as in `SaveContainer.Derive`: `key[i] = ((key[i] ^ xuid[(i + rotation) % 8]) + step * i) & 255`.

## Keys

- **FM4 photo**: AES `e32bd964ca78216a836a2ba8c5687d32` (rotation 1, step 0), HMAC
  `e476ece40a9e7be2f4a85b6b15232f4cbc37d1f2acdc0b708e5bda756b89be66` (rotation 0, step 0). Found by trying every 32-byte
  window of the decrypted `default.xex` (basefile at 0x40F14) against a photo's `metadata` signature; the AES key follows
  at 0x40F34. Table order in FM4: garage AES, garage HMAC, photo HMAC, photo AES. Checked on two real photos and their metadata.
- **FM3 photo (guess)**: the two 16-byte keys after FM3's garage keys in its basefile (0x94D0): `fec443adfd4452bc3817d88cd2ac1cfe`,
  `24cf3f5f381a3ed79bd170d713950d46`. Tried in FM4's roles (HMAC first, AES second) and swapped. **Not checked: no FM3 photo.**
- **FH1 photo** (2027-01-02, checked on two photos): AES `6869732074696d652e00556e61626c65` (rotation 5, step 2), HMAC
  `20746865206f7468657220706c61796572277320636f6e736f6c652061742074` (rotation 4, step 2): slices of the same error message as its other
  keys. Found by trying every window of the decrypted xex. The photo is 1280 x 720.
- **FH2**: FH1's keys, as for the profile. **Not checked: no FH2 photo.**
- FM2: its keys are not stored as plain bytes in the xex; not needed (photos are plain).

A key is used only when the signature matches, so a wrong guess shows "did not open", never a broken picture.

## To test

- [ ] FM3: save a photo in FM3, open Photos. If it does not open, search the FM3 basefile like FM4 (signature of the
      photo's metadata against every window, 16-byte keys, HMAC-SHA1).
- [ ] FH1, FH2: same; first find where they save photos.
- [ ] The page itself (thumbnails, preview, Export, double-click, Open Folder) in the real window: the reader and the
      export were run on the real FM2 and FM4 photos of a real profile (output identical to a hand decryption),
      the window was only built.
