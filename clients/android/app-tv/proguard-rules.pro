# SignalR (phone remote control) deserializes hub messages with Gson by reflection:
# its own message types and Jularr's session payloads must keep their names and fields.
-keep class com.microsoft.signalr.** { *; }
-keep class de.juloc.jularr.core.session.** { *; }
-keepattributes Signature, *Annotation*, InnerClasses, EnclosingMethod
# SignalR logs through slf4j without shipping a binder.
-dontwarn org.slf4j.impl.StaticLoggerBinder
