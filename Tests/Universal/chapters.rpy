# Each chapter changes the marker before the first and last lines. The native
# save metadata distinguishes an early stop, a helper return and an overrun.
default harbor_marker = 0

init python:
    def chapter_probe(data):
        data["harbor_marker"] = harbor_marker
    config.save_json_callbacks.append(chapter_probe)

label start:
    scene expression Solid("#18364c")
    "Which way to the harbor?"
    menu:
        "Coast":
            jump chapter_1
        "Shortcut":
            jump chapter_3

label chapter_1:
    $ harbor_marker = 10
    "We leave at dusk."
    call check_buoy from _buoy_return
    $ harbor_marker += 1
    "The first watch is over."
    jump chapter_2

label check_buoy:
    $ harbor_marker = 11
    "The buoy light is steady."
    return

label chapter_2:
    $ harbor_marker = 20
    "Fog rolls in."
    $ harbor_marker = 21
    "The fog lifts."
    jump chapter_3

label chapter_3:
    $ harbor_marker = 30
    "We approach the harbor."
    $ harbor_marker = 31
    "The boat is moored."
    return
