default persistent.gallery_sunrise = False
default persistent.harbor_note = "original"
image harbor_morning = Solid("#f6b36a")

init python:
    harbor_album = Gallery()
    harbor_album.button("shore")
    harbor_album.unlock_image("harbor_morning")
    harbor_album.button("dawn")
    harbor_album.condition("persistent.gallery_sunrise")
    harbor_album.image("harbor_morning")

screen harbor_gallery():
    vbox:
        textbutton "Morning" action Replay("harbor_replay")
        textbutton "Sunrise" action Replay("harbor_sunrise", locked=not persistent.gallery_sunrise)

label harbor_replay:
    scene harbor_morning
    "A gull crosses the bay."
    $ renpy.end_replay()
    return

label harbor_sunrise:
    scene harbor_morning
    "The sun rises over the harbor."
    $ renpy.end_replay()
    return

default persistent.gallery_flags = {"pier": False, "keep": True}
default persistent.cg_slots = [0, 1]
default persistent.gallery_seen = set()
default persistent.gallery_unused = False
default persistent.gallery_ticket = False
default persistent.gallery_premium = False

init python:
    harbor_album.button("map")
    harbor_album.condition("persistent.gallery_flags['pier'] and persistent.cg_slots[0] == 1")
    harbor_album.image("harbor_morning")
    harbor_album.button("shell")
    harbor_album.condition("'pearl' in persistent.gallery_seen")
    harbor_album.image("harbor_morning")
    harbor_album.button("special")
    harbor_album.condition("persistent.gallery_unused and persistent.gallery_premium")
    harbor_album.image("harbor_morning")
    harbor_room = MusicRoom()
    harbor_room.add("audio/harbor_fixture.ogg")
    harbor_room.add("audio/free_fixture.ogg", always_unlocked=True)

screen gallery_gate():
    if persistent.gallery_ticket:
        textbutton "Ticket" action Replay("harbor_ticket")
    textbutton "Always" action Replay("harbor_free", locked=False)

label harbor_ticket:
    return

label harbor_free:
    return
