# Third-party software

Tributary itself is under the MIT License, see `LICENSE`. It uses the work of others, each under its own licence.

| What | Used for | Licence | How it reaches you |
|---|---|---|---|
| [NAudio](https://github.com/naudio/NAudio) 2.2.1 | Windows audio and MIDI | MIT, below | In the app |
| [.NET 10](https://github.com/dotnet/runtime) | Runs the app | MIT, in `dotnet` of the installed app | Downloaded from Microsoft by the setup, only where it is missing |
| [Microsoft Edge WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2) | The window | BSD-style, in `licenses` of the installed app | In the app |
| Microsoft Edge WebView2 Runtime | Draws the interface | Microsoft's own terms | Downloaded from Microsoft by the setup, only where it is missing |
| [DPDFNet](https://github.com/ceva-ip/DPDFNet) by Ceva, `dpdfnet2_48khz_hr` | Noise removal, Best and Quick | Apache License 2.0, in `src/Tributary.Core/Dsp/voice-LICENSE.txt` | In the app. Changed: `tools/voice-model/convert.py` rounds the large matrices to 16 bits and reorders them. The code that runs it is Tributary's own |
| [Funnel Sans](https://github.com/Dicotype/Funnel) | Lettering in Stream view | SIL Open Font License 1.1, in `src/Tributary.App/ui/FunnelSans-OFL.txt` | In the app |
| [usbip-win2](https://github.com/vadimgrn/usbip-win2) 0.9.8.1 | Driver behind Speakers (Tributary) and Microphone (Tributary) | BSD 2-Clause | Not included. Downloaded from its own release page if you choose to install the device |
| [HidHide](https://github.com/nefarius/HidHide) 1.5.230 | Hides the real controller, for the wireless DualSense | MIT | Not included. Downloaded from its own release page if you choose to install it |
| [vDS](https://github.com/hurryman2212/vds) | How a wired DualSense describes itself over USB | MIT, Copyright (c) 2026 Jihong Min. The text is the one below | In the app, in `UsbPad.cs` |
| [DS5Dongle](https://github.com/awalol/DS5Dongle) | Knowledge of the controller's Bluetooth reports | MIT, Copyright (c) 2026 awalol. The text is the one below | No code of it is included |

## NAudio

Copyright 2020 Mark Heath

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
