# Plan a home office from start to finish

[← User guide](Guide.md)

Try fitting a desk and chair into a room. Use your own measurements or follow the example with a 4 m wall. Click on a laptop wherever the steps say to tap.

## Make a home office

![Start a project, create a room and check the ceiling height.](images/steps/start.png)

- Choose **+ New project**. Name it `Home office`.
- Tap **Create a room → Office → Rectangle**. The picture shows a T-shaped room. The height button is in the same place for a rectangle.
- Enter the ceiling height and tap **Create room**.

## Set the wall behind the desk

![The arrows select a wall. Done saves the length.](images/steps/length.png)

- In **2D**, tap **Edit dimension**.
- Use the arrows to highlight the wall where the desk will sit.
- Check the units. Enter `4` for four metres or use the [feet and inches keypad](controls/Projects.md#numeric-keypad) for your own measurements. Tap **Done**.

## Draw walls

A room with a recess may be easier to draw from scratch. Choose **New project → Draw a floor plan**.

![Draw creates a wall. Anchor adds a point partway along it.](images/steps/draw.png)

- Tap the start and end of the first wall. Use that endpoint to begin the next wall.
- To start halfway along a wall, tap **Anchor** and select the wall. Use **From A** or **From B** to set the distance from one end.
- Return to **Draw**. Connect the last wall to the first point. Tap **Finish outline**.

[Draw connected rooms or move a wall](controls/Build.md#draw-floor-plan)

## Add doors and windows

- In **2D**, tap **Build → Doors / openings**. The door styles appear.

![Tap Doors and openings to see the door styles.](images/room-steps/room-175-before-Doors---openings.png)

- Pick a door and tap its wall. Check which way the door swings. Tap **Add** to keep it.

![Tap Add to place the door. The plan now shows the door swing.](images/room-steps/room-192-before-Commit-opening.png)

- To add a window, choose **Build → Windows**, select a style and tap the wall.

![Tap the wall for the window. The panel shows the proposed location.](images/room-steps/detail-024-before-target-window-wall.png)

- To centre a 1.20 m window on a 4 m wall, leave 1.40 m on each side. Tap **Add** and check the opening in the plan.

![The window panel shows the distances on both sides. The finished wall has a centred window.](images/room-steps/detail-036-before-Commit-opening.png)

[Set the width, height and distance from the corner](controls/Build.md#advanced-dimensions)

## Furnish the room

![Open the library, search by name and save a favourite.](images/steps/find.png)

- Tap **+ Add**. Search for `desk` and tap a picture to place it. Leave space to pull out the chair.
- Drag the desk against the wall. Add a chair the same way.
- Use the heart to keep a shortlist. Tap the heart beside search to see it.

![Find the size, position and copy buttons on a selected item.](images/steps/tools.png)

- Tap the desk and select the triangle. Turn off **Keep proportions** to change only the width.
- Enter the width of your own desk and tap **Apply**.
- Open the position arrows to enter a precise angle. Use **90°** for a quarter turn from zero.

[Resize a shelf in this room](Resize-furniture.md) · [Add your own GLB to the library in Unity](Custom-inventory.md)

## Add a partition

- Choose **2D → Build → Add partition**. The divider appears with its editing tools.

![Add partition is circled. The new divider is selected on the plan.](images/room-steps/room-099-before-Add-partition.png)

- Tap the triangle to open **Partition size**. With **Keep proportions** set to **Off**, lower **Height** to make a low divider.

![The triangle opens the size panel.](images/room-steps/room-102-before-Scale.png)

- Set the width, thickness and height. Tap **Apply** to return to the plan.

![Apply keeps the dimensions and returns to the selected partition.](images/room-steps/room-112-before-Apply.png)

- Tap the crossing arrows. Enter the position and rotation, then check the view in **3D**.

![The crossing arrows open the position and rotation panel.](images/room-steps/room-114-before-Position.png)

## Try finishes

![Select a wall, choose a colour and apply the paint.](images/steps/paint.png)

- Open **… → Surfaces → Walls**.
- Choose the numbered wall behind the desk. Check the highlight before changing the colour.
- Tap a swatch, then **Apply**. Use **Whole room** only if you want to paint every wall.

[Change floorboards, trim and surface colours](controls/Furnish.md#flooring)

## Move the camera

![Open 3D, use the round camera control and return to All rooms.](images/steps/walk.png)

- Tap **3D**. Drag the background to look around the desk.
- Tap the round control to switch from **Free** to **Walk**. Drag the control to move. Drag across the room to turn.
- Walk from the door to the chair. If the desk moves when you try to look around, turn on **… → View only**. Turn it off to edit again.

![Free shows the whole room. Walk puts you inside it.](images/inventory/walk-table.png)

## Manage projects

![Save from the three-dot menu or choose Save and close when you leave.](images/steps/save.png)

- Tap **… → Save** to save and keep working.
- Choose **All rooms → All projects** to leave. If asked, choose **Save and close**.
- Open **Home office** again to check the layout. Tap the name on its card to rename it.

![The room appears on its project card. The same furniture is in place when the project reopens.](images/inventory/reopen-table.png)

## Work with several floors

![Add a level, set the height above the ground floor and duplicate the floor.](images/steps/levels.png)

- Open **All rooms → Add level**.
- Set the elevation. For example, enter `2.75` in metres if that is how far the upstairs floor sits above the ground floor.
- Choose **Duplicate floor**. Copy the rooms if the walls match. Copy the outline if you want to draw a different arrangement upstairs.

## Import a plan

![Open Upload floor plans, pick Files and finish a room if tracing by hand.](images/steps/import.png)

- Choose **New project → Upload floor plans → Files**. Select your PDF or picture.
- Tap **Auto-detect rooms**. Compare both highlighted lengths with the drawing. If they match, tap **Confirm & detect rooms**.
- Check the openings and walls. Choose **Use suggested floor → Create house**.

### Set the scale

![Example drawing with a 4 m line across the top and a 2 m line down the side.](images/steps/scale.png)

- If the highlights are wrong, choose **Set scale manually**.
- Under **First length**, tap both ends of the top dimension line. The field becomes available after the second tap. Choose **Metres**, enter `4` and tap **Done → Set length**.
- Under **Second length**, mark both ends of the side dimension line. Enter `2`, tap **Done**, then **Detect rooms**.
- Use your own printed dimensions. If OIS misses a wall, [trace the room by hand](controls/Capture.md#trace).

## Scan a room

The pictures show the laptop simulator. On iPhone, open **New project → Scan Room → Start scan**.

![Adjust the floor, set the ceiling and choose a corner angle.](images/steps/scan.png)

- Aim where the wall meets the floor. Slide the grid up or down until it sits on the floor. Tap **+**.
- Follow the line straight up to the ceiling and tap **+** again.
- Place the corners in order. Use **90°** for square corners and **Free** for diagonal walls. Changing modes leaves the previous walls in place.

![Close the outline, review wall lengths and create the room.](images/steps/close.png)

- Aim at the first upright line. Tap the yellow checkmark when it appears.
- Tap **Done**. Compare the displayed lengths with a tape measure before relying on them.
- Tap **Create room** to open the plan.

[Correct a point or recover an interrupted scan](controls/Capture.md#scan-room-on-iphone)
