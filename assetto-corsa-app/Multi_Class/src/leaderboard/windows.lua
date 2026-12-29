-- Opens and closes the leaderboard windows for the style chosen in the config window. The bottom bar is drawn
-- on the screen itself and needs none (an empty window would only catch mouse clicks); the relative table
-- belongs to the class table.
local S = require("src/state")

local Windows = {}

function Windows.Update(allowed)
  local show = allowed and S.showLeaderboard
  ac.setWindowOpen("cl_leaderboard", show and S.leaderboardStyle ~= "row")
  ac.setWindowOpen("cl_relative", show and S.leaderboardStyle == "extended" and S.showRelative)
end

return Windows
