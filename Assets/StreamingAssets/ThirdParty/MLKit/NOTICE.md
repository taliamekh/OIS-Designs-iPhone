# Android text recognition

The Android build bundles Google's Latin text recognition model through
`com.google.mlkit:text-recognition:16.0.1`, including its resolved SDK dependencies.
The model is available on first launch without a separate model download.

The ML Kit artifacts identify the [ML Kit Terms of Service](https://developers.google.com/ml-kit/terms)
as their license. Those terms incorporate the [Google APIs Terms of Service](https://developers.google.com/terms).
ML Kit is not described here as an Apache-licensed model.

Plan pixels and recognized text are processed on the device. Google documents
SDK performance/usage metrics and possible SDK update or compatibility requests;
see the [ML Kit terms and privacy explanation](https://developers.google.com/ml-kit/terms)
and [Android SDK data disclosure](https://developers.google.com/ml-kit/android-data-disclosure).

Apple builds use the operating system's Vision framework instead of ML Kit.
