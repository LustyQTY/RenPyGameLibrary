default lanterns = 0
default trail = ""
default map_ready = False
default reached_port = False

init python:
    def harbor_metadata(data):
        data["harbor_probe"] = [lanterns, trail, map_ready, reached_port]
    config.save_json_callbacks.append(harbor_metadata)

label start:
    scene expression Solid("#18364c")
    "At dusk, choose your supplies."
    menu:
        "Carry one lantern":
            $ lanterns += 1
        "Carry three lanterns":
            $ lanterns += 3

    call chart_course from _harbor_chart
    "Which passage shall we take?"
    menu:
        "West pier":
            jump west_pier
        "Locked bridge" if lanterns > 4:
            jump locked_bridge
        "East pier":
            jump east_pier

label chart_course:
    $ map_ready = True
    "The chart is ready."
    return

label locked_bridge:
    $ trail = "locked"
    "That bridge was not available."
    return

label west_pier:
    $ trail = "west"
    scene expression Solid("#0d515a")
    "The last ferry leaves the west pier."
    jump arrive

label east_pier:
    $ trail = "east"
    scene expression Solid("#513568")
    "The last ferry leaves the east pier."
    jump arrive

label arrive:
    call screen harbor_landing
    $ reached_port = _return == "dock"
    show text "{size=52}HARBOR    /    [trail]    /    [lanterns]{/size}" at truecenter
    "The harbor lights are on."
    return

screen harbor_landing():
    vbox:
        align (0.5, 0.5)
        if lanterns > 4:
            textbutton "Not shown" action Return("hidden")
        textbutton "Closed" action Return("closed") sensitive False
        textbutton "Dock" action Return("dock")
