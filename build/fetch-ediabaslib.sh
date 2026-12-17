#!/usr/bin/env sh
# Clones EdiabasLib (GPL-3.0, https://github.com/uholeschak/ediabaslib) at the version this project was written against.
set -e
COMMIT=4c2666a82360e8ded0a2489a820a2b04fc660693
DIR="$(dirname "$0")/../external/ediabaslib"
if [ ! -d "$DIR/.git" ]; then
  git clone --filter=blob:none https://github.com/uholeschak/ediabaslib.git "$DIR"
fi
git -C "$DIR" fetch --depth 1 origin "$COMMIT"
git -C "$DIR" checkout --quiet "$COMMIT"
echo "EdiabasLib $COMMIT in $DIR"
