# Third-party notices

sKTG (SimpleKeyboardToGamepad) relies on the following third-party components. Their licenses are
reproduced below and apply to those components only.

---

## ViGEmBus (virtual gamepad bus driver)

The sKTG installer bundles the official ViGEmBus 1.22.0 setup
(`ViGEmBus_1.22.0_x64_x86_arm64.exe`) and installs it only when the driver is not already present.
The setup is redistributed unmodified from the official ViGEmBus releases:
<https://github.com/nefarius/ViGEmBus/releases>

- Project: ViGEmBus — Virtual Gamepad Emulation Bus
- Author: Nefarius Software Solutions e.U. and contributors
- License: BSD 3-Clause

```
Copyright (c) 2017-2024, Nefarius Software Solutions e.U. and contributors
All rights reserved.

Redistribution and use in source and binary forms, with or without modification,
are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its contributors
   may be used to endorse or promote products derived from this software without
   specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR
ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON
ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

---

## ViGEmClient (Nefarius.ViGEm.Client / ViGEmClient native library)

sKTG uses the `Nefarius.ViGEm.Client` NuGet package (version 1.21.256), which embeds the
native `ViGEmClient.dll` (x64) and loads it at runtime. The library is used unmodified.

- Project: ViGEmClient — ViGEm Client Library
- Author: Nefarius Software Solutions e.U. and contributors
- License: MIT

```
MIT License

Copyright (c) 2017-2024 Nefarius Software Solutions e.U. and contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

## .NET runtime

sKTG is published as a self-contained application, so the Microsoft .NET runtime and WPF
libraries are bundled with the application. They are distributed by Microsoft under the
MIT License and the MIT-licensed .NET runtime license terms.

## Inno Setup (installer only)

The installer was produced with Inno Setup 6 by Jordan Russell and Martijn Laan
(<https://jrsoftware.org/isinfo.php>), used under its own license. Inno Setup is not
redistributed as part of sKTG; only the installer it generates is.
