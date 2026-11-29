"""Build the source-only release and test it against the local Steam installation."""
from hashlib import sha256
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parent
stock = Path(sys.argv[1])
output = Path(sys.argv[2])
names = ("setup_vesper.py", "BuildVesper.cs", "VesperMovement.cs", "native_mod.py",
         "retail_build.py", "hashes.json", "build-target.json", "native-edits.json",
         "Set Up Vesper Collection.cmd", "Play Collection.cmd", "Collection preview.txt")


def digest(file):
    return sha256(file.read_bytes()).hexdigest()


with TemporaryDirectory(dir=root) as scratch:
    tmp = Path(scratch)
    zip_path = tmp / output.name
    with ZipFile(zip_path, "w", ZIP_DEFLATED) as package:
        for name in names:
            package.write(root / name, name)
        package.write(root / "Collection preview.txt", "README.txt")
    install = tmp / "portable"
    with ZipFile(zip_path) as package:
        assert package.testzip() is None
        package.extractall(install)
    files = ("Battlerite.exe", "Battlerite/Gameplay.go.bin", "Battlerite/NetworkStructure.bin",
             "Battlerite/Localization/English.ini", "Battlerite_Data/Managed/MergedUnity.dll")
    before = {file: digest(stock / file) for file in files}
    subprocess.run([sys.executable, str(install / "setup_vesper.py"), str(stock)], check=True)
    client = install / "client"
    private = client / "VesperPrivate"
    for file, expected in before.items():
        assert digest(stock / file) == expected, file
        if file not in ("Battlerite/Gameplay.go.bin", "Battlerite/Localization/English.ini"):
            assert digest(client / file) == expected, file
    # Independent native-codec and registry verification against Steam build 25058153.
    reference = {"Gameplay.go.bin":"ca0e2c48d0887ed44f43a89981f976abd6bf0dc61a2301cf26e8a64dd5fcf8e1",
                 "Localization/English.ini":"671148d2dda5de9ed2282ae4ddbdf1f9a28830430a0e105b39c3dc94e83a9b9f",
                 "NetworkStructure.bin":"17230173f072055c5121ac75aedf220fcbf54f40740157f5366b58d51ed2d90f"}
    for name, expected in reference.items():
        assert digest(private / name) == expected, name
        if name != "NetworkStructure.bin":
            assert digest(client / "Battlerite" / name) == expected, name
    assert digest(private / "NetworkStructure.bin") != before["Battlerite/NetworkStructure.bin"]
    zip_path.replace(output)
    print("Installed and verified both profiles. Steam hashes match before and after.")
