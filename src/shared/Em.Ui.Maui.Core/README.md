# EmSys.Ui.Maui.Core

Namespace: `Em.Ui.Maui.Core`.

.NET MAUI UI components for Em System Android applications. The package includes navigation and account screens, controls, themes, and session storage backed by MAUI SecureStorage. It is a UI library; the `Em.Ui.Maui` application host is separate.

## Compatibility

Targets .NET 10 for Android (`net10.0-android`) with Android API level 24 or later. Depends on `EmSys.Libs`, `EmSys.Ui.Core` and the Firebase Cloud Messaging bindings (`Xamarin.Firebase.Messaging`), used by push notifications (`builder.UsePushNotifications`).

The consuming MAUI project must set `<UseMaui>true</UseMaui>` and reference `Microsoft.Maui.Controls` explicitly, as required by the .NET MAUI SDK.

The package adds its Font Awesome 7 fonts and the default `em_logo` image to the app as `MauiFont`/`MauiImage` items through its `buildTransitive` targets; the app does not need to copy them.

## Install

```sh
dotnet package add EmSys.Ui.Maui.Core --prerelease
```

Source: [Em System](https://github.com/MatrixCode-ID/em-system). License: MIT.
