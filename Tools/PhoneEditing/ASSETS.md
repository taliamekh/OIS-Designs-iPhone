# Lamp alignment

After catalogue hydration, verify the 15 lamp definitions against the original model geometry.

    python Tools/PhoneEditing/verify-lamp-emitters.py --payload-root Assets/StreamingAssets/OisFurniture --catalogue Assets/Resources/OisFurnitureCatalogue.json --report Temp/phone-assets-lamp-verification.json

Run AuthoredLampEmitterTests and OpeningStyleVisualTests in Unity Test Runner to check placement, preview lighting and door and window geometry.
