# The phone app and its libraries read JSON with org.json and need no reflection; AndroidX, Media3, Coil and OkHttp bring
# their own rules. Only the optional offline voice (-PjularrNeuralTtsEnabled) is called from native code by name.
-keep class com.k2fsa.sherpa.onnx.** { *; }
