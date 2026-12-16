# Third-party notices

Em System's document engine and document controls (the `Controls`, `Editors`, `Editing` and `Documents`
areas of `Em.Libs`, and `Em.Ui.Wpf.Controls`) are synced from the MatrixGrid project. They include the works below.
The original license and notice texts are kept unchanged in [`licenses/`](licenses/), and source files ported from
another project keep their `Ported from ...` header. Both are packed with `EmSys.Libs` and `EmSys.Ui.Wpf.Controls`.

## Fonts

- **Roboto Regular and Medium**, from the unhinted Roboto v2.138 release archive (SHA-256
  `70f64c718510a601fbcf752aafe644314dacaeb85474dc689c89787c4a72a728`), by Google. Apache License 2.0; see
  `licenses/Roboto-Apache-2.0.txt`. The font files are unchanged. Used by `Em.Ui.Wpf.Controls`.
- **Noto Sans Regular**. Copyright 2018 The Noto Project Authors. SIL Open Font License 1.1; see
  `licenses/NotoSans-OFL-1.1.txt`. Source: Noto Fonts commit `ffebf8c1ee449e544955a7e813c54f9b73848eac`,
  `hinted/ttf/NotoSans/NotoSans-Regular.ttf`, SHA-256
  `b85c38ecea8a7cfb39c24e395a4007474fa5a4fc864f6ee33309eb4948d232d5`. Embedded in `Em.Libs` for document layout and
  PDF output, and in `Em.Ui.Wpf.Controls` for on-screen rendering.
- **Open Sans Regular and Semibold**, version 1.10, by Google (designed by Steve Matteson). Apache License 2.0 (license
  text in `licenses/Roboto-Apache-2.0.txt`). The font files are unchanged. Used by the `Em.Ui.Maui` host and the MAUI
  mockups in `doc/design`.
- **Font Awesome 7 Free** (7.3.1; Solid, Regular and Brands), by Fonticons, Inc. The font files are licensed under the SIL
  Open Font License 1.1 (license text in `licenses/NotoSans-OFL-1.1.txt`) and the icons under CC BY 4.0. Used by
  `Em.Ui.Maui.Core` and the mockups in `doc/design`.

## Document engine and the spreadsheet and word-processing editors

- **GridCraft**. Copyright (c) 2026 ArtCraft Team and the GridCraft contributors. MIT OR Apache-2.0; see
  `licenses/GridCraft-LICENSE-MIT.txt`, `licenses/GridCraft-LICENSE-APACHE.txt` and `licenses/GridCraft-NOTICE.txt`.
- **WordCraft**. Copyright (c) 2026 ArtCraft Team and the WordCraft contributors. MIT OR Apache-2.0; see
  `licenses/WordCraft-LICENSE-MIT.txt`, `licenses/WordCraft-LICENSE-APACHE.txt` and `licenses/WordCraft-NOTICE.txt`.
- **PdfCraft**. Copyright (c) 2026 ArtCraft Team and the PdfCraft contributors. MIT OR Apache-2.0; see
  `licenses/PdfCraft-LICENSE-MIT.txt`, `licenses/PdfCraft-LICENSE-APACHE.txt` and `licenses/PdfCraft-NOTICE.txt`.

## Image processing

- **Magick.NET** (`Magick.NET-Q8-AnyCPU` 15.1.2). Copyright Dirk Lemstra. Apache License 2.0. It carries the native
  **ImageMagick** library (ImageMagick License, copyright ImageMagick Studio LLC) and the libraries ImageMagick is built
  with; the notice shipped in the package is kept unchanged in `licenses/Magick.NET-NOTICE.txt`. Referenced as a NuGet
  package by `Em.Api.Core` and used only by Image Storage to read image sizes and to generate variants. The notice is
  packed with `EmSys.Libs` and `EmSys.Api.Core`.

## Push notifications

- **Firebase Admin .NET SDK** (`FirebaseAdmin` 3.7.1), copyright Google LLC, Apache License 2.0 (license text in
  `licenses/Roboto-Apache-2.0.txt`), with the Google API client libraries it depends on (`Google.Apis.Auth` and
  related packages, Apache License 2.0, copyright Google LLC). Referenced as a NuGet package by `Em.Api.Core` and used
  only by the push notification sender and the service account key check.
- **Firebase Cloud Messaging** for Android (`Xamarin.Firebase.Messaging` 126.0.1 and its dependencies). The .NET
  bindings are MIT licensed by Microsoft; the Firebase Android SDK they carry is Apache License 2.0, copyright Google
  LLC. Referenced as a NuGet package by `Em.Ui.Maui.Core` and used only by push notifications.
- **Material Icons** "notifications" glyph, by Google. Apache License 2.0 (license text in
  `licenses/Roboto-Apache-2.0.txt`). Redrawn as the Android vector drawable `em_notification` in `Em.Ui.Maui.Core`.
