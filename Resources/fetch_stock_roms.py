#!/usr/bin/env python3
"""Fetch the stock ROM dumps used by the golden unit tests and sort them into Resources/StockROMs/.

    python3 Resources/fetch_stock_roms.py [--ref <git ref>]

Source: https://github.com/pazi88/Siemens_ms45_RR-definitions ("Stock ROMs/").
The dumps are BMW firmware and are gitignored; this script is how they get (re)created.

Layout produced:
    Resources/StockROMs/<MS45.0|MS45.1|unknown>/<tunes|full-flash|mpc>/<original file name>
    Resources/StockROMs/SOURCE.txt        repo URL, commit and the list of files with SHA-256

Files without an extension get ".bin". Files are sorted by size (tune 0x1D000, full flash 0x100000, MPC 0x70000) and by the DME type found inside the file:
tune: software ref at 0x10, full flash: hardware ref at 0x6031C, MPC: the full flash it pairs with (flash number at
0x60310 is the MPC number at 0x100 plus 500). Anything else is reported and skipped.
"""
import argparse, hashlib, os, shutil, subprocess, sys, tempfile

REPO = "https://github.com/pazi88/Siemens_ms45_RR-definitions.git"
HERE = os.path.dirname(os.path.abspath(__file__))
DEST = os.path.join(HERE, "StockROMs")
SIZES = {0x1D000: "tunes", 0x100000: "full-flash", 0x70000: "mpc"}
GEN = {b"0044560": "MS45.0", b"0044570": "MS45.1"}


def gen_of(data, offset):
    field = data[offset:offset + 12]
    for ref, name in GEN.items():
        if ref in field:
            return name
    return None


def number(data, offset):
    try:
        return int(data[offset:offset + 10].decode("ascii"))
    except ValueError:
        return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ref", default=None, help="git ref to check out (default: default branch)")
    args = ap.parse_args()

    with tempfile.TemporaryDirectory(prefix="ms45-stock-") as tmp:
        repo = os.path.join(tmp, "repo")
        cmd = ["git", "clone", "--quiet", REPO, repo] if args.ref else ["git", "clone", "--quiet", "--depth", "1", REPO, repo]
        subprocess.run(cmd, check=True)
        if args.ref:
            subprocess.run(["git", "-C", repo, "checkout", "--quiet", args.ref], check=True)
        commit = subprocess.run(["git", "-C", repo, "rev-parse", "HEAD"], check=True, capture_output=True, text=True).stdout.strip()

        src = os.path.join(repo, "Stock ROMs")
        files = []
        for root, _, names in os.walk(src):
            for n in sorted(names):
                p = os.path.join(root, n)
                with open(p, "rb") as f:
                    files.append((os.path.relpath(p, src), f.read()))
        files.sort()

        flashes = [(rel, d) for rel, d in files if len(d) == 0x100000]
        placed, skipped = [], []
        for rel, data in files:
            kind = SIZES.get(len(data))
            if kind is None:
                skipped.append((rel, len(data)))
                continue
            if kind == "tunes":
                gen = gen_of(data, 0x10)
            elif kind == "full-flash":
                gen = gen_of(data, 0x6031C)
            else:
                gen = None
                n = number(data, 0x100)
                for frel, fdata in flashes:
                    fn = number(fdata, 0x60310)
                    if n is not None and fn is not None and fn - n == 500:
                        gen = gen_of(fdata, 0x6031C)
                        break
            placed.append((rel, data, gen or "unknown", kind))

        if os.path.isdir(DEST):
            shutil.rmtree(DEST)
        names = {}
        lines = []
        for rel, data, gen, kind in placed:
            name = os.path.basename(rel)
            if not os.path.splitext(name)[1]:
                name += ".bin"  # e.g. upstream "FLASH29BL802C": keeps the file gitignored and picked up by the tests
            folder = os.path.join(DEST, gen, kind)
            os.makedirs(folder, exist_ok=True)
            if (gen, kind, name) in names:
                name = rel.replace(os.sep, "__")  # same file name in two source folders
            names[(gen, kind, name)] = rel
            with open(os.path.join(folder, name), "wb") as f:
                f.write(data)
            lines.append(f"{hashlib.sha256(data).hexdigest()}  {gen}/{kind}/{name}  <-  Stock ROMs/{rel}")

        with open(os.path.join(DEST, "SOURCE.txt"), "w") as f:
            f.write(f"{REPO}\ncommit {commit}\n\nsha256  path in this folder  <-  path in the repo\n")
            f.write("\n".join(lines) + "\n")

    counts = {}
    for _, _, gen, kind in placed:
        counts[(gen, kind)] = counts.get((gen, kind), 0) + 1
    for (gen, kind), n in sorted(counts.items()):
        print(f"{gen:8} {kind:11} {n}")
    print(f"placed {len(placed)} files, skipped {len(skipped)}: {skipped}")
    print(f"repo commit {commit}")


if __name__ == "__main__":
    sys.exit(main())
