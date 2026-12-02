#!/bin/sh
# Builds the zip that is uploaded in nopCommerce admin (Configuration > Local plugins > "Upload plugin or theme").
#
#   build/package.sh [--no-build] <nopCommerce src folder> [output folder]
#
#   <nopCommerce src folder>   the folder with NopCommerce.sln (nopCommerce 5.00)
#   [output folder]            where the zip is written; default: dist/ in this repository
#   --no-build                 package what is already built in
#                              <src>/Presentation/Nop.Web/Plugins/Payments.GoPay
#
# Without --no-build the plugin is built in the Release configuration (CONFIGURATION=Debug changes that),
# together with the nopCommerce projects it references.
# Result: <output folder>/Payments.GoPay-<version>.zip, the version being the one of plugin.json.
# Needs: zip, and dotnet (SDK 10) unless --no-build is given.
set -eu

REPO="$(cd "$(dirname "$0")/.." && pwd)"
PROJECT="$REPO/Nop.Plugin.Payments.GoPay/Nop.Plugin.Payments.GoPay.csproj"
FOLDER=Payments.GoPay

BUILD=1
if [ "${1:-}" = "--no-build" ]; then BUILD=0; shift; fi
[ $# -ge 1 ] || { sed -n '2,13p' "$0" | sed 's/^# \{0,1\}//' >&2; exit 2; }
[ -f "$1/NopCommerce.sln" ] || { echo "package.sh: $1 has no NopCommerce.sln" >&2; exit 2; }
NOP_SRC="$(cd "$1" && pwd)"
OUT="${2:-$REPO/dist}"
BUILT="$NOP_SRC/Presentation/Nop.Web/Plugins/$FOLDER"

# plugin.json: "Version": "1.0.0", "SupportedVersions": [ "5.00" ]
field() { sed -n "s/.*\"$1\"[^\"]*\"\([^\"]*\)\".*/\1/p" "$REPO/Nop.Plugin.Payments.GoPay/plugin.json" | head -1; }
VERSION="$(field Version)"
NOP_VERSION="$(field SupportedVersions)"
SYSTEM_NAME="$(field SystemName)"
[ -n "$VERSION" ] && [ -n "$NOP_VERSION" ] && [ -n "$SYSTEM_NAME" ] || { echo "package.sh: cannot read plugin.json" >&2; exit 1; }

# the assembly carries the same version as plugin.json
PROJECT_VERSION="$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' "$PROJECT" | head -1)"
[ "$PROJECT_VERSION" = "$VERSION" ] || { echo "package.sh: plugin.json has version $VERSION, the project file has $PROJECT_VERSION" >&2; exit 1; }

if [ "$BUILD" -eq 1 ]; then
  rm -rf "$BUILT"
  dotnet build "$PROJECT" -c "${CONFIGURATION:-Release}" -p:NopSrcDir="$NOP_SRC" -nologo -v q
fi
[ -f "$BUILT/plugin.json" ] && [ -f "$BUILT/Nop.Plugin.Payments.GoPay.dll" ] || { echo "package.sh: no built plugin in $BUILT" >&2; exit 1; }
grep -q "\"Version\"[^\"]*\"$VERSION\"" "$BUILT/plugin.json" || { echo "package.sh: the build in $BUILT is not version $VERSION" >&2; exit 1; }

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT
mkdir -p "$STAGE/$FOLDER" "$OUT"
# debug symbols stay out of the zip
(cd "$BUILT" && tar -cf - --exclude '*.pdb' --exclude '.DS_Store' .) | (cd "$STAGE/$FOLDER" && tar -xf -)

# nopCommerce reads this file to know what the archive holds
cat > "$STAGE/uploadedItems.json" <<EOF
[
  {
    "Type": "Plugin",
    "SupportedVersion": "$NOP_VERSION",
    "DirectoryPath": "$FOLDER/",
    "SystemName": "$SYSTEM_NAME",
    "SourceDirectoryPath": ""
  }
]
EOF

ZIP="$(cd "$OUT" && pwd)/$FOLDER-$VERSION.zip"
rm -f "$ZIP"
(cd "$STAGE" && zip -q -r -X "$ZIP" uploadedItems.json "$FOLDER")
echo "$ZIP"
