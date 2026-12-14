# JBL Tune 680NC control protocol

Worked out from Android Bluetooth HCI snoop logs of the official JBL Headphones app and from what the headphones answered on Windows. There is no official documentation. Only what is listed here was verified.

## Channel

A vendor BLE GATT service. Its UUID is the ASCII text `excelpoint.com`.

| | UUID | Properties |
|---|---|---|
| Service | `65786365-6c70-6f69-6e74-2e636f6d0000` | |
| Requests (app → headphones) | `65786365-6c70-6f69-6e74-2e636f6d0002` | Write, Write Without Response |
| Messages (headphones → app) | `65786365-6c70-6f69-6e74-2e636f6d0001` | Read, Notify |

The phone app uses **Write Request** (with response). The battery is the standard Battery Service (`0x180F` / `0x2A19`).

## Frame

All numbers are little-endian.

```
00 DD | type(2) | 01 00 | length(2) | body
```

`length` is the number of body bytes.

| type | Meaning |
|---|---|
| `01 00` | read |
| `02 00` | write |
| `03 00` | event (sent by the headphones on their own) |

### Requests (no status code)

- Read: the body is a list of 2-byte ids.
  `00 DD 01 00 01 00 06 00 18 00 19 00 1A 00` reads `0x18`, `0x19` and `0x1A`.
- Write: `id(2) value_length(2) value`.
  `00 DD 02 00 01 00 05 00 18 00 01 00 FF` sets `0x18` to `FF`.

### Messages from the headphones

The body starts with a 2-byte **status** (`00 00` = success), followed by TLVs: `id(2) length(2) value`.

- Read answer (type `01`): the requested ids and their values.
- Write acknowledgement (type `02`): `00 DD 02 00 01 00 02 00 00 00`.
- Event (type `03`): after a write the headphones send all three noise-control switches; after a button press only one of them (whose value does not always match the new state, so read again after an event).

> Requests have **no** status code. An early version added `00 00` before the body like the incoming messages have. The headphones then read it as "id `0x0000`, length `0x18`" and hung until they were turned off and on.

## Noise control

Three switches. `FF` = on, `7F` = off (the top bit). Turning one on makes the headphones turn the others off.

| id | Mode |
|---|---|
| `0x18` | Noise Cancelling |
| `0x19` | Ambient Aware |
| `0x1A` | TalkThru |
| all `7F` | Off ("Ambient sound control off") |

Example, Noise Cancelling turned on from the app:

```
→ 00 DD 02 00 01 00 05 00 18 00 01 00 FF
← 00 DD 03 00 01 00 11 00 00 00 18 00 01 00 FF 19 00 01 00 7F 1A 00 01 00 7F
← 00 DD 02 00 01 00 02 00 00 00
```

**Off:** only `0x18 = 7F` is honoured. Setting `0x19` or `0x1A` to `7F` is acknowledged (status `00 00`) but ignored. From Ambient Aware, `0x18 = 7F` usually turns everything off directly; when it does not, switching to Noise Cancelling first and then setting `0x18 = 7F` always works.

The headphone button cycles Ambient Aware → Off → Noise Cancelling. TalkThru is reachable only from the app.

## Other ids seen (not used)

| id | Seen as |
|---|---|
| `0x2E` | `01`, sent as an event whenever the channel is opened |
| `0x2F` | the phone app writes `01` when it connects |
| `0x08` | serial number (ASCII) |
| `0x0A` | Bluetooth address, reversed |
| `0x100B` | event on some button presses |

## Windows notes

- Keeping a `GattSession` with `MaintainConnection = true`, or keeping GATT services open, stops Windows from disconnecting the headphones from Bluetooth settings ("Couldn't disconnect"). The app opens the channel only when needed and releases everything afterwards.
- Re-opening the channel within a few seconds of closing it fails (`0x8065000D` while subscribing), presumably while Windows is still closing the LE link. The app waits and retries.
- .NET caches the WinRT objects; a disposed `BluetoothLEDevice` can come back from `FromBluetoothAddressAsync` already closed. The app runs a garbage collection after releasing everything.
- Connecting through the audio driver (`KSPROPERTY_ONESHOT_RECONNECT`) only brings up the audio profiles, not the LE link; the app requests the LE link (`MaintainConnection`) while the channel is open.
- Disconnecting needs the request on both the stereo endpoint and the Hands-Free endpoint, otherwise the microphone stays connected.
