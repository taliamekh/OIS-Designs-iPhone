# The managed importer calls both classes by name through Unity's JNI bridge.
-keep class ca.ois.planimport.PlanImportActivity { public *; }
-keep class ca.ois.planimport.PlanImportDecoder { public *; }
-keep class ca.ois.planimport.PlanTextRecognition { public *; }
