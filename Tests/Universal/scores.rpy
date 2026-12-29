# Synthetic priorities. Several tempting choices have a delayed cost.
default dummy = 0
default captain_aff = 1
default mate_trst = 3
default on_watch = 1
default signal_ignored = False
default harborpath = True
default chart_style = 0
default captainpath = True
default captain_points = 0
default cash = 0
default flag = False
default reject_offer = False
default take_pass = False
default tide_open = True
default storm = False
default harbor_keys = 0
default spare_tokens = 0
default sign_log = False
default sailor_points = 0
default collect_bell = False
default sound_bell = False

init python:
    def route_rewards(data):
        data["watch_scores"] = [captain_aff, mate_trst, dummy]
        data["watch_route"] = [captainpath, captain_points, cash, flag]
    config.save_json_callbacks.append(route_rewards)

label start:
    scene expression Solid("#203847")
    "We are on watch."
    menu:
        "Go home":
            $ MainMenu(confirm=False)()
        "Sail":
            pass
    menu:
        "Count waves":
            $ dummy += 1000
        "Offer help":
            if on_watch == 1:
                $ captain_aff += 2
    menu:
        "Boast":
            "One."
            "Two."
            "Three."
            $ mate_trst += 5
        "Watch sunrise":
            pause(0.01)
            $ renpy.pause(0.01, hard=True)
            $ persistent.gallery_sunrise = True
    menu:
        "Share":
            $ captain_aff += 2
            $ mate_trst += 2
        "Focus":
            "Focus on the task."
            $ mate_trst += 4
    menu:
        "Take command":
            "The crew gathers on deck."
            "We arrange a vote."
            "The captain steps aside."
            pause 0.05
            $ captainpath = False
            $ captain_aff += 10
        "Keep the captain":
            pass
    menu:
        "Collect a bounty":
            $ cash += 500
        "Help the captain":
            $ captain_points += 1
    menu:
        "Leave the mast bare":
            pass
        "Raise the signal":
            $ flag = True
    # The payoff comes after the branches merge and 30 shared lines pass.
    "A wave strikes the bow."
    "Spray flies over the rail."
    "The clouds part."
    "A gull circles overhead."
    "We hear the bell."
    "The tide turns."
    "A rope creaks."
    "The deck dries in the sun."
    "A sail appears to the east."
    "It draws closer."
    "The boatswain calls out."
    "The lookout answers."
    "We steady the helm."
    "A breeze fills the sail."
    "We cross the channel."
    "The coast comes into view."
    "We pass a fishing boat."
    "The water grows shallow."
    "A buoy bobs nearby."
    "We slow down."
    "A lighthouse marks the headland."
    "The sun is low."
    "We round the point."
    "The harbor is in sight."
    "A pilot boat approaches."
    "The crew gathers at the rail."
    "The pilot looks up."
    "He takes out his glass."
    "He studies our mast."
    "The captain waits."
    if flag:
        $ captain_points += 2
    menu:
        "Cut across the shoals":
            jump portfail
        "Follow the pilot":
            pass
    menu:
        "Ignore the light":
            $ signal_ignored = True
        "Acknowledge the light":
            pass
    menu:
        "Chart A":
            pass
        "Chart B":
            $ chart_style += 1
        "Chart C" if False:
            $ chart_style += 2
        "Chart D" if False:
            $ chart_style += 3
        "Chart E":
            $ chart_style += 4
    if signal_ignored:
        $ harborpath = False
    call pilot_detour
    menu:
        "Return to the pier":
            jump pier_detour
        "Watch the beacon":
            pass
    # The reward lives beyond the menu, before a distinct jump.
    $ beacon_points = 0
    $ beacon_points += 2
    jump sunset
label pier_detour:
    "We returned to port."
    jump sunset
label sunset:
    "We sailed home at sunset."
    menu:
        "Decline the offer":
            $ reject_offer = True
        "Keep the offer":
            pass
    menu:
        "Leave the bell":
            pass
        "Collect the bell":
            $ collect_bell = True
    if reject_offer:
        $ sailor_points -= 2
    if collect_bell:
        $ sound_bell = True
    menu:
        "Leave the pass":
            pass
        "Take the pass":
            $ take_pass = True
    if sound_bell:
        $ sailor_points += 1
    menu:
        "Leave the log blank":
            pass
        "Sign the log":
            $ sign_log = True
    menu:
        "Enter the cove" if ((take_pass and tide_open) or (take_pass and storm)):
            jump harbor_replay
        "Stay aboard":
            pass
    if sign_log:
        jump shared_dock
    "The tide turns."
label shared_dock:
    $ sailor_points += 1
    menu:
        "Keep a coin":
            $ spare_tokens += 1
        "Take a key":
            $ harbor_keys += 1
    menu:
        "Keep another coin":
            $ spare_tokens += 1
        "Take another key":
            $ harbor_keys += 1
    if harbor_keys >= 2:
        jump harbor_replay
    else:
        jump portfail

label pilot_detour:
    menu:
        "Abandon ship":
            $ captain_points += 3
            jump abandon_ship
        "Keep watch":
            return
label abandon_ship:
    $ captainpath = False
    return

label portfail:
    "The keel strikes a rock."
    "Our voyage is over."
    return
