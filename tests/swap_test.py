"""python tests/swap_test.py: find out when the game picks up a loot filter that changed on disk.

Works on its own file, "PoETool Test.filter", and swaps it the same way PoETool does. No other filter is touched.
The answers are kept in tests/swap_result.txt.
"""
import ctypes.wintypes
import os
import pathlib

documents = ctypes.create_unicode_buffer(260)
ctypes.windll.shell32.SHGetFolderPathW(None, 5, None, 0, documents)
folder = pathlib.Path(documents.value) / "My Games" / "Path of Exile 2"
test = folder / "PoETool Test.filter"
result = pathlib.Path(__file__).with_name("swap_result.txt")
normal = (folder / "PoETool 5 Uber Strict.filter").read_bytes()
answers = []


def coloured(rgb):
    return f"Show\r\n\tSetFontSize 45\r\n\tSetTextColor 255 255 255 255\r\n\tSetBackgroundColor {rgb} 255\r\n\r\n".encode() + normal


def swap(content):
    new = test.with_name(test.name + ".new")
    new.write_bytes(content)
    os.replace(new, test)


def note(what, answer):
    answers.append(f"{what}: {answer}")
    result.write_text("\n".join(answers) + "\n", encoding="utf-8")


def yes(question):
    while True:
        answer = input(f"   {question} (y/n) ").strip().lower()
        if answer[:1] in ("y", "n"):
            return answer[:1] == "y"


try:
    swap(normal)
    input('\nIn the game: Options, Game, Item Filter, pick "PoETool Test".\n'
          "Drop an item on the ground to look at. Then press Enter here. ")
    swap(coloured("255 0 255"))
    print("\nThe filter file now makes every label bright PINK. Leave Options closed from here on:\n"
          "do each step, look at an item on the ground (drop one again if needed), and answer.")
    found = None
    for what in ("Do nothing, just look", "Go to another area", "Go to character select, then back in with the SAME character",
                 "Go to character select, then in with ANOTHER character", "Log out to the LOGIN SCREEN, then log in again",
                 "Close the game completely and start it again"):
        print(f"\n-> {what}.")
        pink = yes("Are the labels pink?")
        note(what, "pink, new filter loaded" if pink else "still the old filter")
        if pink:
            found = what
            break

    swap(coloured("0 160 0"))
    print("\nThe file now makes every label GREEN.\n-> Type /reloaditemfilter in the game's chat.")
    note("/reloaditemfilter", "works" if yes("Are the labels green?") else "does not work")

    swap(b"This is not a loot filter\r\n" + normal)
    print("\nThe file is now broken on purpose.\n-> Reload once more: the same command, or the reload button in Options.")
    note("Broken file", input("   What does the game do? Type a few words: "))
    input("\nPick your usual filter again in Options. Then press Enter here. ")
    print("\nThe game picks up a new filter at:", found or "none of the steps")
finally:
    test.unlink(missing_ok=True)
    print("The test filter is gone. Answers are in", result)
