# Privacy

Tributary has no account, no advertising and no statistics. Its makers get no data from you or your PC. Your microphone, your apps' sound, your recordings and your settings stay on your PC. Noise removal runs there too.

Tributary contacts other computers only for this:

| When | Who | What for | Can you avoid it? |
|---|---|---|---|
| Shortly after every start and then once a day, or once an hour while GitHub doesn't answer | GitHub | To ask for the number of the newest version | Yes, under **Settings > Updates** |
| You press **Look for an update** | GitHub | The same, at once | Don't press it |
| You press **Update now** | GitHub | To download the new version | Don't press it |
| You press **Install** under **Tributary in Windows** | GitHub | To download the [usbip-win2](https://github.com/vadimgrn/usbip-win2) driver | Don't press it |
| You press **Install** under **Wireless DualSense** | GitHub | To download the [HidHide](https://github.com/nefarius/HidHide) driver | Don't press it |
| The setup runs on a PC without .NET 10 or WebView2 | Microsoft | To download them | Install them yourself first |

As with any website, GitHub and Microsoft then see your IP address. Tributary adds nothing about you, at most its own name. Their own statements say what they do with it: [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement), [Microsoft](https://privacy.microsoft.com/privacystatement).

The window is drawn by Microsoft Edge WebView2, which is part of Windows 11. It only opens pages from your own PC. Like Edge, it updates itself and may send Microsoft technical data of its own.

HidHide brings an updater of its own, which Windows starts once a day. It looks for new versions of HidHide, without Tributary, and goes when you uninstall HidHide.

Other programs on your PC can control Tributary over `localhost` with the token in your settings folder. It can't be reached from the network.

When you choose Tributary's microphone in another app, that app gets the mix you made for it. What it does with that is up to the app.
