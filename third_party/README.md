# Third-party files

| File | What | Source | License |
|---|---|---|---|
| `fonts/PlusJakartaSans-SemiBold.ttf`, `-Bold.ttf`, `-ExtraBold.ttf` | The tray panel's and the setup window's font, three static weights. Embedded in the exe, unmodified; loaded for the app only (nothing installed in Windows). | [tokotype/PlusJakartaSans](https://github.com/tokotype/PlusJakartaSans) at commit `18d1cd2f7ea10481919d2f05c1f7064b7307fc26`, `fonts/ttf/`. SHA-256: SemiBold `65dbcedb6596a41c30869729eb31cb57d1f5edfe365684314bba8a1994eaa4cb`, Bold `5f5342ef76862b5b5365d1dff1a667629dfa484e388dd602552f647219c3870f`, ExtraBold `7d60d21b5dec501c77437e80aabd539f1d7a7b0ac7d4ada361d4d42abc7c55ea` | SIL Open Font License 1.1, text in `fonts/PlusJakartaSans-OFL.txt` |
| `../res/icons/*.png` (leaf, scale, bolt) | The modes' icons in the tray panel: 256 px white masks, tinted when drawn, embedded in the exe. **scale** and **bolt** are adapted from Phosphor's `scales-fill` and `lightning-fill` (the scale stretched so it fills the same square as the leaf; the bolt turned upright, keeping its own proportions); **leaf** was drawn for this app. | [Phosphor Icons](https://phosphoricons.com) for scale and bolt; leaf: this project | MIT for scale and bolt, text in `icons/Phosphor-LICENSE.txt`; leaf GPL-3.0-or-later like the app |

No driver is shipped or installed.
