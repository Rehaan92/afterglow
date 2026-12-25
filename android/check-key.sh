#!/usr/bin/env bash
# Checks the two GitHub secrets that sign the app and says what is wrong with them. It never prints their values.
# Usage: KEY=... AFTERGLOW_KEY_PASSWORD=... check-key.sh file-to-write-the-key-to
say() { echo "::error title=Signing key::$1"; exit 1; }
bad="is not the text that make-key.ps1 copied. Run the script again and update that secret."
[ -n "$KEY$AFTERGLOW_KEY_PASSWORD" ] || say "Neither ANDROID_KEY nor ANDROID_KEY_PASSWORD exists. Check that both are repository secrets under Settings, Secrets and variables, Actions."
[ -n "$KEY" ] || say "The secret ANDROID_KEY does not exist, or its name is spelled differently."
[ -n "$AFTERGLOW_KEY_PASSWORD" ] || say "The secret ANDROID_KEY_PASSWORD does not exist, or its name is spelled differently."
(umask 077; printf %s "$KEY" | base64 -d > "$1" 2> /dev/null) && [ "$(wc -c < "$1")" -gt 1000 ] || say "ANDROID_KEY $bad (It has ${#KEY} characters; about 5700 are expected.)"
[ ${#AFTERGLOW_KEY_PASSWORD} = 48 ] || say "ANDROID_KEY_PASSWORD $bad (It has ${#AFTERGLOW_KEY_PASSWORD} characters; 48 are expected.)"
openssl pkcs12 -in "$1" -passin env:AFTERGLOW_KEY_PASSWORD -noout 2> /dev/null || say "ANDROID_KEY_PASSWORD does not open ANDROID_KEY, or the key is damaged. Run make-key.ps1 again and update both secrets."
echo "Both secrets are right."
