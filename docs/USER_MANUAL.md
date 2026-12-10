# CompassTrackerExplorer User Manual

**Version covered:** 1.1.0.0 (version code 5)
**Software by:** Invisible Mountain, LLC
**Support:** [support@invisiblemountainllc.com](mailto:support@invisiblemountainllc.com)

---

## Contents

1. [Overview & What the App Does](#1-overview--what-the-app-does)
2. [System Requirements & Installation](#2-system-requirements--installation)
3. [Getting Started (First Launch & Quick Walkthrough)](#3-getting-started-first-launch--quick-walkthrough)
4. [Core Features & Step-by-Step Usage](#4-core-features--step-by-step-usage)
   - [4.1 Moving around the app](#41-moving-around-the-app)
   - [4.2 Import](#42-import)
   - [4.3 Database](#43-database)
   - [4.4 Geofences](#44-geofences)
   - [4.5 Manage and Explore Databases](#45-manage-and-explore-databases)
   - [4.6 DB Utilities](#46-db-utilities)
   - [4.7 Open Google Earth Web / Open SondeHub.org](#47-open-google-earth-web--open-sondehuborg)
   - [4.8 Settings](#48-settings)
   - [4.9 About](#49-about)
5. [Settings, Data Storage & File Locations](#5-settings-data-storage--file-locations)
6. [Troubleshooting & Common Errors](#6-troubleshooting--common-errors)
7. [Appendix: Reference Tables & Glossary](#7-appendix-reference-tables--glossary)

---

## 1. Overview & What the App Does

CompassTrackerExplorer is a Windows desktop app for exploring **radiosonde landing predictions**. A radiosonde is a small instrument package carried up by a weather balloon; when the balloon bursts, the package falls back to the ground. Services such as [SondeHub](https://www.sondehub.org) publish where each radiosonde is predicted to land.

With this app you can:

- **Load data** into a private database on your own computer, either from a **CSV file** or by **querying SondeHub** directly.
- **Browse and sort** the stored radiosondes in a table.
- **Filter** them by location (a circle around a point, or a polygon "geofence" you draw), altitude, distance from your home position, date received, sonde ID, and flags.
- **Mark** rows as **Favorites** or **MarkDelete** (a "marked for deletion" flag), and open any row in **Google Earth Web** or **SondeHub**.
- **Find a "hot spot"**: the smallest circle that contains a number of landing points you choose.
- **Export** what you see to a **CSV** file or a **KML** map file you can import into Google Earth Web.
- **Organize** your data across a **main database** and **ten archive databases**, compare them, merge them, de-duplicate them, and back them all up in a single zip file.
- **Save your settings** to a file and restore them later.

Everything is stored locally on your PC. The app only uses the internet when you ask it to (SondeHub queries, opening web links), as described in [Section 2](#system-requirements).

![Screenshot: The main window showing the left navigation menu and the Import page](images/placeholder.png)

### Key terms you will see

| Term | Meaning in this app |
|------|---------------------|
| **Sonde ID** | The unique name of a radiosonde (the `RadiosondeID` column). |
| **Predicted landing** | Where the radiosonde is expected to land: the **Lat**, **Lon**, and **Alt** columns. All filters, distances, and map markers use this position. |
| **LOS position** | The radiosonde's most recently reported position (`LOS_Lat`, `LOS_Lon`, `LOS_Alt`). |
| **AGL** | "Above ground level." In this app: the last reported altitude (`LOS_Alt`) minus the predicted landing altitude (`Alt`). |
| **Recovery / RecoveredBy** | Whether someone has recovered the radiosonde, and who. |
| **Favorites** | A yes/no flag you set on a row to keep track of interesting ones. |
| **MarkDelete** | A yes/no flag you set on a row to remember that you intend to delete it. It does **not** delete anything by itself. |
| **Geofence** | A named polygon (three or more corner points) used as a filter. |
| **Archive** | One of ten extra databases (`archive1` to `archive10`) for storing groups of rows separately from the main database. |
| **Reference position** | Your "home" location, used to calculate the **Distance** column. |

---

## 2. System Requirements & Installation

### System requirements

| Item | Requirement |
|------|-------------|
| Operating system | Windows 10 version 1809 (build 17763) or newer. Windows 11 is supported. |
| Installer type | 64-bit (x64-compatible) Windows installer. |
| Extra software | None to install separately. The app ships with the runtime pieces it needs. |
| Screen | The window opens at about 1280 × 900 (scaled for your display). The Database page is wide, so a larger screen is more comfortable. |
| Internet | **Optional.** Needed only for: SondeHub queries, the **Open Google Earth Web** / **Open SondeHub.org** menu items, the per-row **Open in Google Earth Web / SondeHub** commands, and for Google Earth to display the marker icons in exported KML files (they are loaded from `maps.google.com`). |
| A web browser | Needed to view maps on Google Earth Web and SondeHub. |

### Installing

1. Open the project's **Releases** page on GitHub and download the latest installer: **`CompassTrackerExplorer-Setup.exe`**.
2. Double-click the installer.
3. Windows may ask whether to install **for all users** or **for the current user only**. Choose whichever you prefer.
4. Read and accept the license (the app is released under the MIT License).
5. Keep the default install folder (`Program Files\CompassTrackerExplorer`) or pick another.
6. Optionally tick the **desktop shortcut** option (it is unticked by default).
7. Click **Install**, then leave **Launch CompassTrackerExplorer** ticked on the last page if you want to start the app right away.

![Screenshot: Installer wizard final page with the Launch option](images/placeholder.png)

A **Start menu** folder named *CompassTrackerExplorer* is created with the app shortcut and an **Uninstall** shortcut.

### Updating

Download the newer installer from the Releases page and run it. Your data and settings live in a separate folder (see [Section 5](#5-settings-data-storage--file-locations)), so they are not part of the installed program files.

### Uninstalling

Use the **Uninstall** shortcut in the Start menu folder, or Windows **Settings → Apps**. The installer does not include any step that deletes your data folder, so your databases and settings stay on disk unless you delete the folder yourself.

---

## 3. Getting Started (First Launch & Quick Walkthrough)

### First launch

When you start CompassTrackerExplorer for the first time it automatically creates its main database and the ten archive databases (all empty). The first page you see is **Import**, showing **Stored radiosonde rows: 0**.

The app starts with these defaults:

- Units: **Imperial** (miles, feet). You can switch to Metric in Settings.
- KML marker color: red (`#E81123`), size 0.6, "Small circle" icon, "Clamp to ground" on.
- A starting **User Reference Position** of latitude **44.9672**, longitude **-103.7716**, altitude **3120 ft**. The **Alternate Ref Position** on the Database page starts at the same latitude/longitude. Change these to your own location (see Step 2 below).

### Quick walkthrough (about 10 minutes)

This walkthrough takes you from an empty app to a map in Google Earth Web.

**Step 1: Get some data.** Choose one:

- **From SondeHub:** on the **Import** page, under **Query SondeHub**, enter your latitude, longitude, a search distance, and click **Query SondeHub**. (The first time, you must click **Acknowledge** on a short notice.)
- **From a CSV file:** on the **Import** page click **Choose file and import**, pick your `.csv` file, then click **Append** in the dialog. (See [4.2](#42-import) for the file format.)

The page then shows the number of rows stored and the date range of the data.

**Step 2: Set your home position (recommended).** The app starts with a built-in reference position (see the defaults above), so change it to your own location. Open the menu (the "hamburger" icon in the top-left), choose **Settings**, and under **User Reference Position** type your **Latitude** and **Longitude**. Settings save automatically.

**Step 3: Look at your data.** Click **View DB** on the Import page (or choose **Database** in the menu). You will see a table of radiosondes. Click any column header (for example **Received**) to sort.

**Step 4: Filter it.** In the filter panel at the top of the Database page, make sure **Radius** is selected, enter a **Latitude**, **Longitude**, and **Radius**, and click **Apply**. The count in the top-right tells you how many rows match.

**Step 5: Export a map.** Click **Save or Export results**, choose **Export filtered KML** as the destination, and click **Overwrite**. (For file exports the **Append** button is greyed out; **Overwrite** simply means "save the file". See [Export and save results](#export-and-save-results).) Pick a place to save the file.

**Step 6: View it.** Choose **Open Google Earth Web** in the menu. In Google Earth Web, choose **Projects**, then **Import KML file**, and select the file you just saved.

![Screenshot: A KML export of landing points displayed in Google Earth Web](images/placeholder.png)

---

## 4. Core Features & Step-by-Step Usage

### 4.1 Moving around the app

The window has no tabs. Instead, there is a **navigation menu** on the left. It is collapsed by default; click the **hamburger icon (☰)** in the top-left corner to open it.

| Menu item | What it does |
|-----------|--------------|
| **Import** | Load data from a CSV file or SondeHub. This is the page that opens at start-up. |
| **Database** | Browse, sort, filter, flag, and export the rows in the main database. |
| **Geofences** | Create, edit, import, export, and apply polygon filters. |
| **Manage and Explore Databases** | Copy, compare, exchange, merge, de-duplicate, name, back up, and restore the main and archive databases. |
| **DB Utilities** | Compact, clear, or rename individual databases. |
| **Open Google Earth Web** | Opens `https://earth.google.com/web/` in your browser. |
| **Open SondeHub.org** | Opens `https://www.sondehub.org` in your browser. |
| **About ...** | Version and support information. |
| **Settings** (bottom of the menu) | Units, reference position, KML appearance, and settings backup. |

The **Database**, **Geofences**, **Manage and Explore Databases**, and **DB Utilities** pages have a **back arrow (←)** button at the top-left that returns you to the page you came from.

**Mouse and keyboard.** The app does not define its own keyboard shortcuts. Standard Windows behavior applies: **Tab** moves between controls, **Enter** presses the highlighted button, and in the Database table you can use **Ctrl+click** and **Shift+click** to select several rows. **Right-click** a row for the row menu. Hovering over a sonde ID, a date, a coordinate, a sort header, or a button often shows a tooltip.

**Messages.** Most pages show results and errors in a colored banner near the top of the page (green = success, yellow = warning, red = error, blue = information). You can close a banner with its **X**. Actions that cannot be undone ask you to confirm in a pop-up dialog first.

![Screenshot: The navigation menu expanded, showing all menu items](images/placeholder.png)

---

### 4.2 Import

**Page title:** *Radiosonde import*

The top of the page shows two facts about your **main database**:

- **Stored radiosonde rows**: how many rows it holds.
- **Data received (oldest – newest, local time)**: the date range of the **Received** values.

The buttons **Choose file and import** and **View DB** (jumps to the Database page) sit at the top.

#### Import a CSV file

1. Click **Choose file and import**.
2. Select a `.csv` file.
3. A dialog titled **Import CSV into the main database** appears and tells you how many rows were found. Choose:
   - **Append**: adds new radiosondes to what you already have. If a sonde ID is already in the database, the row with the **most recent Received time** is kept. If the times are the same, the row with **Recovery = true** wins. If both are recovered, the existing row is kept.
   - **Overwrite**: **deletes everything** in the main database and replaces it with the file's rows. **This cannot be undone.**
   - **Cancel**: nothing changes.
4. A banner reports the result, for example *"12 new unique entries added … 3 existing entries updated with newer data, 5 duplicate or older entries skipped."* If some rows were invalid, it also says how many were skipped and shows the first few reasons.

A line at the bottom of the page remembers the time and result of the last import.

> **Tip:** *Overwrite* keeps every row in the file exactly as is, including repeated sonde IDs. *Append* always collapses repeated IDs to one row each.

**What the CSV file must look like**

- Plain **comma-separated** text with a **header row** on the first line. Tab-separated files are rejected with a specific message.
- The header must include a **RadiosondeID** column (the names `SondeID` and `ID` also work).
- Every other column is optional. Header names are not case-sensitive, and spaces, underscores, and punctuation are ignored (so `LOS_Lat`, `los lat`, and `LOSLAT` are all the same).
- Every data row must have the **same number of columns** as the header.
- Empty cells and the word `null` are treated as "no value".

| Column | Also accepted as | What it holds |
|--------|------------------|---------------|
| `RadiosondeID` (required) | `SondeID`, `ID` | Unique sonde name |
| `Recovery` | | `true`/`false` (or `1`/`0`) |
| `Lat` | `Latitude` | Predicted landing latitude (decimal degrees) |
| `Lon` | `Longitude` | Predicted landing longitude (decimal degrees) |
| `Alt` | `Altitude` | Predicted landing altitude, in **feet** |
| `TimeReceived` | `Time`, `Timestamp` | Date and time received. If the value has no time-zone, it is treated as **UTC**. |
| `LOS_Lat`, `LOS_Lon` | | Last reported position |
| `LOS_Alt` | | Last reported altitude, in **feet** |
| `Vel_H`, `Vel_V` | | Horizontal / vertical velocity (stored as given) |
| `Type` | | Sonde type |
| `RecoveredBy` | | Who recovered it |
| `Notes` | `Description` | Free text |
| `Favorites` | | `true`/`false` (or `1`/`0`); blank means false |
| `MarkDelete` | | `true`/`false` (or `1`/`0`); blank means false |

A file exported from this app (see [Export](#export-and-save-results)) uses exactly these columns, so you can import it again later.

![Screenshot: Import CSV dialog with Append, Overwrite, and Cancel buttons](images/placeholder.png)

#### Query SondeHub

This section fetches radiosonde summaries directly from SondeHub (`api.v2.sondehub.org`). Each radiosonde becomes **one row**: its predicted landing position plus its latest reported position, time, velocity, and type. Only radiosondes that have a landing prediction are imported.

| Field | What to enter |
|-------|---------------|
| **Latitude / Longitude** | The center of the area to search. Both are required; on a new install they start at the **User Reference Position** from Settings. |
| **Distance** (km or mi) | How far around that point to search. The unit follows your Settings choice. Starts at **100 mi** (or **160 km** with metric units); clear it to search with no radius. |
| **Limit** | How many radiosondes to fetch, **1 to 200**. Starts at **200**; clear it to let SondeHub use its default. |
| **Received from** (Month / Day / Year) | Start date, at **00:00 UTC**. |
| **Received to** (Month / Day / Year) | End date, up to the **current UTC time of day** on that date. |
| **When importing** | **Add to database** (merges using the same rules as CSV *Append*) or **Replace all rows** (clears the main database first, **cannot be undone**). |

Then click **Query SondeHub**.

- **The first time**, a dialog titled *Welcome to your first SondeHub query!* asks you not to repeatedly query the same data and reminds you that results are **limited to 200 radiosondes** at a time. Click **Acknowledge** to continue. If a query returns exactly 200 entries, you are probably missing data: narrow your search (smaller distance or a shorter date range).
- The dates start as yesterday and today; Distance and Limit start at 100 mi (160 km) and 200 on a fresh install, and Latitude/Longitude start at your **User Reference Position** from Settings. Your last query's values (position, distance, limit, dates) are remembered the next time you open the page.
- A query always needs a latitude and longitude. "Received from" must be earlier than "Received to".

![Screenshot: The Query SondeHub section filled in with a location, distance, and dates](images/placeholder.png)

---

### 4.3 Database

**Page title:** *Database rows*

This page lists the rows of the **main database** and is where you filter, sort, flag, and export. The top-right corner shows a count, such as **250 rows**, **37 of 250 rows match**, or **Latest 1,000 of 4,210 rows**.

> **Display limit:** the table shows at most **1,000 rows**. When more rows match, the count says so (for example *1,000+ matching*). **Exports are not limited** — CSV, KML, and copy-to-database actions always use *all* matching rows, not just the 1,000 you see. Rows are listed newest-added first unless you sort.

![Screenshot: The Database page with the filter panel above the table](images/placeholder.png)

#### The table columns

| Column | Meaning |
|--------|---------|
| **ID** | A running number (1 = oldest received) among the rows currently shown. It changes when you filter. |
| **Sonde** | Sonde ID. |
| **Received** | When the data was received, in your **local time**. |
| **Lat / Lon** | Predicted landing position. |
| **Distance** | Distance from your reference position (blank if none is set; see below). |
| **Alt** | Predicted landing altitude, shown in feet (Imperial) or meters (Metric) to match your Settings and the column header. |
| **AGL** | Last reported altitude minus predicted landing altitude, in the same unit as **Alt**. |
| **Type** | Radiosonde type. |
| **Recovery** | Yes / No / — (unknown). |
| **RecoveredBy** | Who recovered it. |
| **Favorites** | Yes / No. |
| **MarkDelete** | Yes / No. |

Fields that are not shown in the table (such as **Notes**, **LOS** position, and **velocity**) are still stored, and they appear in CSV and KML exports.

#### Sorting

Click a column header to sort:

1. First click: **descending** (↓).
2. Second click: **ascending** (↑).
3. Third click: sorting for that column is switched **off**.

You can sort by **several columns**: columns are sorted in the order you clicked them (hover over a header to see its priority). Empty values always go to the bottom.

The **Favorites** and **MarkDelete** headers have a **fourth click**: after *ascending*, the next click filters the table to show **only flagged rows** (a filter icon appears in the header). Click the header again to restore your previous filter.

#### Distance and reference positions

The **Distance** column and the **Max distance** filter measure from a **reference position**. There are two choices, chosen with the **Distance from** switch (under **Alternate Ref Position**):

- **Use Settings**: your **User Reference Position** from the Settings page.
- **Use Alternate**: the **Alternate Ref Position** latitude/longitude you type on this page.

The Alternate Ref Position and your choice are remembered between sessions. If the chosen source has no latitude/longitude, a yellow banner says *"Reference position required"* and Distance stays blank.

#### Filtering

Choose how to limit by **location** (at the top of the filter panel), and optionally narrow further under **Narrow results**. Then click **Apply**. The line at the bottom of the panel (for example *"Filter: within 50 km of 43.8, -114.2, AGL at or below 3000 m."*) always tells you what is active.

> **Important:** edits in the filter boxes are not used until you click **Apply**. Exports and bulk actions use the **applied** filter. The applied filter stays in effect while you move between pages but is **forgotten when you close the app**.

**Location filter**

- **Radius:** enter **Latitude**, **Longitude**, and **Radius** (in km or miles, following Settings). Rows whose predicted landing lies within that distance are kept. Leave all three blank to skip the location filter.
- **Geofence:** pick a **Saved geofence** from the list and choose **Fence direction**:
  - **Fence in**: keep rows *inside* the polygon.
  - **Fence out**: keep rows *outside* the polygon (rows with no position are kept too).
  Use **Manage...** to jump to the Geofences page.

**Narrow results (optional)**: these can be combined with any location filter and with each other:

| Filter | What it does |
|--------|--------------|
| **Max AGL** | Keep rows with AGL at or below this value. Rows missing either altitude are excluded. |
| **Max landing alt** | Keep rows whose predicted landing altitude is at or below this value. |
| **Max distance** | Keep rows within this distance of the active reference position. Needs a reference position. |
| **Received from / to** | Dates as `YYYY-MM-DD` (for example `2026-11-01`), in **local time**, **inclusive**. You may fill in just one. |
| **Sonde ID pattern** | Wildcards: `*` = any characters, `?` = exactly one character, `#` = exactly one digit. Not case-sensitive. Example: `Y05*`. |
| **Favorites only** | Show only rows flagged as favorites. |
| **MarkDelete only** | Show only rows flagged for deletion. |
| **Exclude recovered sondes** | Hide rows where Recovery is Yes. |

The altitude and distance boxes are labeled with your current units (m/ft, km/mi).

Click **Clear filter** to remove every filter and empty all the boxes.

![Screenshot: Narrow results panel expanded with date, AGL, and sonde ID pattern fields](images/placeholder.png)

#### Working with rows

**Select rows** by clicking (one row) or Ctrl/Shift+clicking (several). **Right-click** a row to open the row menu (right-clicking an unselected row selects just that row; right-clicking inside an existing selection keeps the selection):

| Menu item | What it does |
|-----------|--------------|
| **Set selected rows to favorites** | Sets Favorites = Yes on the selected rows. |
| **Mark selected rows for deletion** | Sets MarkDelete = Yes on the selected rows. |
| **Clear favorites** | Sets Favorites = No on the selected rows. |
| **Clear MarkDelete** | Sets MarkDelete = No on the selected rows. |
| **Open in Google Earth Web** | Opens a map at that row's predicted landing position. Requires exactly **one** row that has coordinates. |
| **Open in SondeHub** | Opens SondeHub for that sonde. The map is centered halfway between your reference position and the sonde (or on the sonde if no reference position is set). Requires exactly **one** row with coordinates. |
| **Delete selected rows directly...** | After a confirmation, **permanently deletes** the selected rows. **Cannot be undone.** |

Two buttons clear flags in bulk. Both act on every row matching the **applied filter** (or on all rows if there is none), not just the rows you can see:

- **Clear displayed favorites**
- **Clear displayed MarkDelete**

> **Reminder:** MarkDelete is only a label. To actually remove rows, use **Delete selected rows directly...** (Database page) or the tools on **DB Utilities** / **Manage and Explore Databases**.

![Screenshot: The row right-click menu](images/placeholder.png)

#### Hot Spot

A hot spot is the **smallest circle that encloses a number of landing points** — a way to find where radiosondes cluster.

1. Apply any filter you want first (the hot spot is calculated from the rows currently shown, up to the 1,000-row display limit, and only rows that have a landing position count).
2. In the box next to the **Hot Spot** button, type the number of points (a whole number, **3 or more**; it starts at 3).
3. Click **Hot Spot**.
4. A dialog asks **Flag hot-spot rows as favorites?** Choose **Yes** to set Favorites on the rows inside the circle, or **No** to leave favorites alone.
5. Choose where to save the **KML** file (suggested name `hotspot-<N>points-<date>-<time>.kml`).
6. A banner reports the circle's radius and how many points it encloses.

The KML shows every point in the view, with a translucent circle drawn on top. If there are fewer positioned rows than the number you asked for, you will see *"Not enough positions."*

#### KML color options (on the Database page)

These three controls change how markers are colored in the KML you export from this page:

- **Auto color KML**: **off** = every marker uses your single marker color (Settings); **on** = markers are grouped into color bins.
- **KML color field**: what to group by: **Received**, **Distance**, **Alt**, **AGL**, **Recovery**, **Favorites**, or **RecoveredBy**.
- **No. color bins**: **2 to 5**. For **Recovery** and **Favorites** it is always **2** (yes/no).

Bins are worked out from the rows shown in the table. With *Received*, the newest rows keep the base color; with *Distance*, *Alt*, and *AGL*, the lowest values keep the base color; with *RecoveredBy*, rows without a recoverer use the base color. When the export finishes, the confirmation message describes exactly how markers were colored.

#### Export and save results

Click **Save or Export results**. A small panel opens with a **Destination** list and the buttons **Cancel**, **Append**, and **Overwrite**.

| Destination | What happens |
|-------------|--------------|
| **Export filtered CSV** | Saves all matching rows to a `.csv` file (same columns as import, so it can be re-imported). Suggested name `radiosonde-rows-<date>-<time>.csv`. |
| **Export filtered KML** | Saves all matching rows with a landing position to a `.kml` file for Google Earth. Suggested name `radiosonde-landings-<date>-<time>.kml`. |
| **Main DB** | Replaces the main database with the matching rows (**cannot be undone**; rows that don't match the filter are removed). |
| **Archive 1 … Archive 10** (shown by the name you gave them) | Copies the matching rows into that archive database. |

For **CSV**, **KML**, and **Main DB**, click **Overwrite** (the **Append** button is disabled and its tooltip says *"Append is only available for archive databases."*). For an **archive**, choose:

- **Append**: merges the rows into the archive. For a sonde ID that is already there, the newer **Received** time wins, then **Recovery = true**, then the row you are exporting. Older duplicates in the archive are removed.
- **Overwrite**: after confirmation, **replaces everything** in that archive with the matching rows (de-duplicated by sonde ID, keeping the latest). **Cannot be undone.**

If no filter is applied, you will be asked to confirm with **Export all rows** (*"No filter applied"*) before a CSV or KML export starts.

**What a KML export contains**

- A folder **Predicted landing positions**: one marker per row that has a landing position (rows without one are skipped and counted in the message). Each marker is named `<SondeID> — <date time> UTC` and carries the row's details (sonde ID, received time, predicted and LOS positions/altitudes, velocities, type, recovery, recovered-by, notes, and the distance between the predicted landing and last reported position).
- Optionally a **Geofence boundary** folder (see Settings → *Include geofence polygon*) and a **Reference circle** folder (see Settings → *Include Reference Circle*).
- Marker color, size, icon, and "clamp to ground" follow your **Settings**.

**Viewing a KML in Google Earth Web:** open [earth.google.com/web](https://earth.google.com/web/), choose **Projects**, then **Import KML file**.

> The CSV file is saved with a UTF-8 byte-order mark (so Excel opens it correctly). The KML file is UTF-8 without one.

---

### 4.4 Geofences

**Page title:** *Geofences*

A **geofence** is a named polygon. Once saved, you can use it as a filter on the Database page and draw its outline in KML exports. The top-right shows how many geofences are saved.

![Screenshot: The Geofences page with the saved list on the left and the editor on the right](images/placeholder.png)

#### Layout

- **Left panel, "Saved geofences":** the list (with the number of vertices for each), plus **New geofence** and **Import from KML**.
- **Right panel:** the editor for the selected geofence.

#### Create a geofence

1. Click **New geofence**.
2. Type a **Name** (up to 80 characters; names must be unique).
3. Enter at least **three vertices** (corner points). Either:
   - **Paste** them into the large box as `latitude, longitude` pairs, one pair per line, then click **Parse and replace vertices**. Separators can be commas, spaces, or tabs. A semicolon also starts a new pair. Blank lines and lines beginning with `#` are ignored. Example:
     ```
     44.1234, -114.5678
     44.2000, -114.4000
     44.0500, -114.4200
     ```
   - or click **Add vertex** and type the latitude and longitude in the boxes. Use the **up/down arrow** buttons to reorder points and the **trash** button to delete one.
4. Click **Save**.

Latitude must be between −90 and 90, longitude between −180 and 180. The polygon automatically closes: the last point connects back to the first. A counter under the list tells you how many vertices you have (*"2 vertices. A geofence needs at least 3."*).

> If you paste text and click **Save** without clicking *Parse*, the app parses it for you.

#### Other buttons

| Button | What it does |
|--------|--------------|
| **Save** | Saves the geofence (creating it or updating it). |
| **Delete** | After confirmation, deletes the selected geofence. **Cannot be undone.** |
| **Export fence to KML** | Saves the polygon and numbered vertex markers as a `.kml` file (named `<name>-geofence`). Afterwards a dialog offers **Open Google Earth Web**. |
| **Use as filter** | Saves, then applies this geofence as your location filter and jumps to the **Database** page. Combine with the **Fence direction** switch: **Fence in** (keep rows inside) or **Fence out** (keep rows outside). |
| **Import from KML** | Reads a `.kml` file and saves a new geofence from it (see below). |

#### Import a geofence from KML

Click **Import from KML** and pick a `.kml` file. The app uses the **first polygon or path with at least three points**; if there is none, it uses all the separate **point placemarks**. The new geofence is named **`ImportedKML` + the file's last-modified date and time** (for example `ImportedKML20261117-173434`) — you can rename it and click **Save**.

---

### 4.5 Manage and Explore Databases

**Page title:** *Manage and Explore Databases*

The app has **eleven** databases: the **Main DB** and **Archive 1 – Archive 10**. This page lets you move rows between them, compare them, and back them all up. In every operation on this page, **a radiosonde is identified by its sonde ID**; if a database contains several rows for one sonde, the one with the latest received time is the one that counts.

![Screenshot: Manage and Explore Databases page with the A, B, and Operation selectors](images/placeholder.png)

#### Copy and compare

1. Choose database **A** (starts as the Main DB) and database **B** (an archive; it can be any database except A).
2. Choose an **Operation**:

   | Operation | What it does |
   |-----------|--------------|
   | **Copy A to B** / **Copy B to A** | Copies rows from the source to the destination, de-duplicated by sonde ID. Controlled by **Copy mode** (below). |
   | **Exchange A and B** | Swaps the entire contents of the two databases, after confirmation. Cannot be undone. The Copy mode switch does not apply. |
   | **Compare A and B** | Lists sonde IDs that exist only in A and only in B, and says how many are in both. |
   | **Check A for duplicates** / **Check B for duplicates** | Finds repeated sonde IDs inside one database and offers to delete the older copies. |

3. Set **Copy mode**:
   - **Append**: adds only sonde IDs the destination does not already have. Nothing is overwritten.
   - **Overwrite**: replaces *everything* in the destination with the source's rows (a yellow warning appears, and you are asked to confirm). **Cannot be undone.**
4. Click **Perform Operation**. Click **Cancel** to reset the selectors to their starting values and clear any comparison.

The small text under the selectors shows the row count of A and B.

**After "Compare A and B"** a **Comparison results** card appears with two lists: **Unique to A** and **Unique to B**. Each row shows the sonde ID, received time, latitude, longitude, and altitude (in feet or meters, with the unit shown, following your Settings). Choose a **Merge action** and click **Commit merger operation**:

| Merge action | Effect |
|--------------|--------|
| **Merge uniques into A** | Copies the rows that exist only in B into A. |
| **Merge uniques into B** | Copies the rows that exist only in A into B. |
| **Exclude uniques from A** | **Deletes** the rows from A that are not in B (after confirmation). |
| **Exclude uniques from B** | **Deletes** the rows from B that are not in A (after confirmation). |

The comparison refreshes after each commit.

**Duplicate check:** if duplicates are found, a dialog tells you how many rows would be removed. **Delete duplicates** keeps the entry with the latest received time for each sonde ID and deletes the rest (**cannot be undone**). Choose **Cancel** to leave everything as it is.

#### Archive names

Expand **Archive names** to give each archive a friendly name instead of `archive1.db`. Names are saved as you type, and appear everywhere an archive is listed (including the export panel and **DB Utilities**). Clear the box to go back to the file name.

#### Backup and restore

- **Create Backup** saves **one `.zip` file** containing the main database and all ten archives (even empty ones). The suggested name is `compass-tracker-databases-<date>-<time>.zip`.
- **Restore Backup**:
  1. Pick a backup `.zip`.
  2. In the **Select databases to restore** dialog, tick the databases you want (ones not in the zip are greyed out and labeled *"not in backup"*) and click **Continue**.
  3. A confirmation lists what will happen to each database. It uses the **Copy mode** switch: **Append** adds only sonde IDs not already present; **Overwrite** replaces each selected database's rows with the backup's rows.
  4. Click **Restore** (or **Overwrite and restore**). **This cannot be undone.**

> **What a backup does and does not include:** a restore brings back **radiosonde rows** only. It does **not** restore your **saved geofences** or your **archive names** (your current archive names are kept). To keep geofences, export them to KML from the Geofences page. To keep your settings, use the **Settings backup** feature.

---

### 4.6 DB Utilities

**Page title:** *DB Utilities*

Lists the **Main DB** and all ten archives, each with its **row count** and the **date range** of its data (local time).

1. Click a database in the list.
2. Use the buttons on the right:

| Button | What it does |
|--------|--------------|
| **Compact** | Rebuilds the database file to reclaim unused disk space. Your data is unchanged. |
| **Delete (clear all rows)** | After confirmation, **permanently removes every radiosonde row** from that database. Saved geofences are kept. **Cannot be undone.** |
| **Rename** | (Archives only) Type an **Alias** and click **Rename**. Leave the box empty and click **Rename** to remove the alias. The main database cannot be renamed. |

![Screenshot: DB Utilities page with a database selected](images/placeholder.png)

---

### 4.7 Open Google Earth Web / Open SondeHub.org

These two menu entries simply open your default web browser:

- **Open Google Earth Web** → `https://earth.google.com/web/`
- **Open SondeHub.org** → `https://www.sondehub.org`

If your computer can't open the link, a dialog shows the address so you can paste it into a browser yourself.

---

### 4.8 Settings

Open **Settings** at the bottom of the menu. **Changes are saved automatically** as you make them.

![Screenshot: The Settings page](images/placeholder.png)

#### Distance units

| Choice | Distances | Altitudes |
|--------|-----------|-----------|
| **Metric** | kilometers | meters |
| **Imperial** (default) | miles | feet |

This changes the labels and units for the radius filter, Max distance, Max AGL, Max landing alt, the Distance column, the SondeHub query distance, and the reference radius/altitude below. Values you have already entered are re-displayed in the new unit (not re-typed).

#### User Reference Position

Your "home" location. It is used for the Distance column and Max distance filter, and optionally to draw a circle on KML exports.

| Field | Notes |
|-------|-------|
| **Latitude (°)** | −90 to 90, decimal degrees. Starts at 44.9672. |
| **Longitude (°)** | −180 to 180, decimal degrees. Starts at -103.7716. |
| **Altitude** (m or ft) | Saved for your reference only; it is not used to draw the circle. Starts at 3120 ft (shown as about 951 m if you choose Metric). |
| **Radius** (km or mi) | The size of the reference circle. Starts empty. |

If you clear a field, it stays empty; the starting value does not come back. (To get all the starting values back, see [Resetting the app's settings](#resetting-the-apps-settings).)

Coordinates are **WGS 84 decimal degrees**, the same system Google Earth uses. (West longitudes and south latitudes are negative.)

#### KML file settings

| Setting | Details |
|---------|---------|
| **Marker color** | Click the color circle, choose a color (hex box available), and click **Done** (or **Cancel**). Default `#E81123`. |
| **Marker scale** | Marker size, **0.5 to 1.5** (default 0.6). |
| **Marker icon** | Small circle (default), Shaded dot, Star, Crosshairs, Target, or Triangle. |
| **Clamp to ground** (default **on**) | **On:** markers are placed at each row's **predicted landing position** and hug the terrain. **Off:** markers are placed at each row's **last reported (LOS) position, with its altitude** (falling back to the predicted position if there is no LOS position). |

#### KML export overlays

| Setting | Details |
|---------|---------|
| **Include geofence polygon** (default **on**) | When the export is filtered by a geofence, the geofence outline is drawn too. |
| **Include Reference Circle** (default **off**) | Draws a circle at your reference position using the radius above. It is a drawing only; it never filters rows. If you turn it on before setting latitude, longitude, and radius, the switch turns itself back off and a warning appears. |

#### Filter coordinates

A reminder that the latitude/longitude you type in filters are treated as WGS 84 decimal degrees.

#### Settings backup

- **Export settings to csv**: saves all your settings to a `.csv` (suggested name `compass-tracker-settings-<date>-<time>.csv`).
- **Import settings from csv**: loads settings from such a file. If the file came from a different app version, you are asked whether to **Import anyway**. A banner reports how many settings were applied and how many were skipped.

The settings file includes: units, marker color, scale, icon, clamp-to-ground, geofence/circle overlays, auto-color options, your reference position and radius, the Alternate Ref Position and its on/off choice, and your last SondeHub query values. It does **not** include your data, geofences, or archive names.

---

### 4.9 About

Shows the app name, **Version** and **Version code**, "Software by Invisible Mountain, LLC", and the support e-mail link. Click the e-mail address to write to support.

---

## 5. Settings, Data Storage & File Locations

### Where your information lives

Everything the app stores is under one folder on your PC:

```
%LOCALAPPDATA%\CompassTrackerExplorer\
```

(This usually expands to `C:\Users\<your name>\AppData\Local\CompassTrackerExplorer\`. Paste the `%LOCALAPPDATA%\...` text into the File Explorer address bar to open it.)

| File | What it is |
|------|-----------|
| `compasstracker.db` | The **main database**: radiosonde rows and your saved **geofences**. |
| `archive1.db` … `archive10.db` | The ten **archive databases**. |
| `settings.json` | Your settings, SondeHub query values, Alternate Ref Position, and the archive names. |
| `crash.log` | Created only if the app hits an unexpected error. See [Troubleshooting](#6-troubleshooting--common-errors). |

The databases are standard **SQLite** files. Close the app before copying them by hand. For routine backups, use **Create Backup** on the *Manage and Explore Databases* page instead.

### Files the app creates for you

| Feature | File type | Suggested name |
|---------|-----------|----------------|
| Export filtered CSV | `.csv` | `radiosonde-rows-YYYYMMDD-HHMM` |
| Export filtered KML | `.kml` | `radiosonde-landings-YYYYMMDD-HHMM` |
| Hot Spot | `.kml` | `hotspot-<N>points-YYYYMMDD-HHMM` |
| Export fence to KML | `.kml` | `<geofence name>-geofence` |
| Create Backup | `.zip` | `compass-tracker-databases-YYYYMMDD-HHMM` |
| Export settings | `.csv` | `compass-tracker-settings-YYYYMMDD-HHMM` |

You choose the final name and folder in the standard Windows save dialog.

### Settings reference (all defaults)

| Setting | Where to change it | Default |
|---------|--------------------|---------|
| Distance units | Settings → Distance units | Imperial |
| Reference latitude / longitude / altitude | Settings → User Reference Position | 44.9672 / -103.7716 / 3120 ft |
| Marker color | Settings → KML file settings | `#E81123` |
| Marker scale | Settings → KML file settings | 0.6 (range 0.5–1.5) |
| Marker icon | Settings → KML file settings | Small circle |
| Clamp to ground | Settings → KML file settings | On |
| Include geofence polygon | Settings → KML export overlays | On |
| Include Reference Circle | Settings → KML export overlays | Off |
| Auto color KML | Database page | Off |
| KML color field | Database page | Received |
| No. color bins | Database page | 3 (range 2–5) |
| Reference radius | Settings → User Reference Position | empty |
| Alternate Ref Position (latitude / longitude) | Database page | 44.9672 / -103.7716 |
| "Distance from" choice | Database page | Use Settings |
| SondeHub query fields | Import page | Dates: yesterday → today; Position: User Reference Position; Distance: 100 mi (160 km); Limit: 200 |

### Limits at a glance

| Item | Limit |
|------|-------|
| Rows shown in the Database table | 1,000 |
| Radiosondes per SondeHub query | 200 (1–200 can be requested) |
| Archive databases | 10 |
| Geofence name length | 80 characters |
| Archive name (alias) length | 80 characters (in DB Utilities) |
| Minimum geofence vertices | 3 |
| Minimum Hot Spot points | 3 |
| KML color bins | 2–5 |
| KML marker scale | 0.5–1.5 |

### Units and time

- **Altitudes** are stored in **feet**. Your altitude filters and the exported KML data are converted to your chosen unit as described on each screen.
- **Distances** from the app's calculations are great-circle (straight over the Earth's surface).
- The **Received** column and date filters use your **local time**. SondeHub queries and CSV timestamps without a time zone use **UTC**. KML marker names show times in UTC.

### Resetting the app's settings

Make a copy with **Export settings to csv** first if you want to keep them. Then close the app and delete (or rename) `settings.json` in the data folder. The next time the app starts it uses the defaults listed above. Your databases are not affected.

---

## 6. Troubleshooting & Common Errors

### Import problems

| What you see | What it means / what to do |
|--------------|----------------------------|
| *"The file is missing the required 'RadiosondeID' column in its header row."* | The first line of the CSV must contain a column called `RadiosondeID` (or `SondeID` / `ID`). Open the file in a text editor and check the header. |
| *"The file appears to be tab-separated. Export it as a comma-separated CSV and try again."* | In your spreadsheet program, save/export as **CSV (comma delimited)**. |
| **Nothing imported:** *"No data rows were found in the file."* | The file has a header but no data rows, or it is empty. |
| *"Row 12: expected 16 columns but found 15."* | That row has a different number of cells than the header (often a stray comma or unquoted text with a comma). Fix it in the file and re-import. |
| *"Row 5: 'abc' is not a valid number for Lat."* (or *…valid boolean value…*, *…valid timestamp…*) | A cell contains text the app cannot read. Correct it or leave it blank. Rows with problems are skipped; the rest are still imported, and the banner turns yellow. |
| *"RadiosondeID is empty."* | A row has no sonde ID and was skipped. |
| I used **Overwrite** by mistake. | There is no undo. If you have a backup zip (*Manage and Explore Databases → Restore Backup*) or an earlier CSV export, restore from it. |

### SondeHub query problems

| What you see | What to do |
|--------------|------------|
| *"Enter a latitude and a longitude to search around."* | Fill in both position boxes. |
| *"'Received from' must be earlier than 'Received to'."* | Fix the dates. |
| **Nothing imported** / *"No radiosondes matched the query."* | Widen the distance or date range. Only sondes with a landing prediction are imported. |
| *"SondeHub returned 4xx/5xx …"* or another **SondeHub query failed** message | The server rejected the request or is unavailable, or you are offline. Check your connection and try again later. Avoid repeating the same query. |
| Exactly 200 radiosondes came back. | You are hitting the 200 limit. Narrow the search. |

### Database page problems

| What you see | What to do |
|--------------|------------|
| **"No rows stored yet. Import a CSV first."** | The main database is empty. Import data first. |
| **"No rows match this filter."** | Widen or **Clear filter**. |
| **Distance column is blank**, or *"Reference position required."* | Set a reference position: **Settings → User Reference Position** (if *Use Settings* is selected) or enter the **Alternate Ref Position** (if *Use Alternate* is selected). Rows with no landing position also show a blank distance. |
| *"Set a Reference Position on the Settings page before using Max distance."* / *"Enter an Alternate Ref Position before using Max distance."* | **Max distance** needs the active reference position. |
| **Check the filter values:** *"Enter a latitude between -90 and 90…"*, *"Enter a radius greater than 0 km."*, *"Max AGL must be 0 or greater."*, *"…enter the date as YYYY-MM-DD, for example 2026-11-01."*, *"The Received from date must be on or before the Received to date."* | Correct the field named in the message and click **Apply** again. |
| My export contains more rows than the table shows. | Normal. The table shows at most 1,000 rows; exports use every matching row. |
| My changes in the filter boxes did nothing. | Click **Apply**. |
| My filter disappeared. | Filters are kept only while the app is open. |
| *"No coordinates to open"* (right-click menu) | Select exactly one row that has latitude and longitude. |
| **Not enough positions** / **Check point count** (Hot Spot) | Use a whole number of at least 3, and make sure at least that many displayed rows have a landing position. |

### Export problems

| What you see | What to do |
|--------------|------------|
| **Nothing to export** | There are no rows, or none match the filter. Widen or clear the filter. |
| *"Skipped N rows without predicted landing coordinates."* | Those rows have no Lat/Lon, so they can't be placed on a map. They are still in the CSV export. |
| The map markers don't show their icons in Google Earth. | Google Earth loads the icons from the internet; check your connection. |
| Markers appear at a different place than expected. | See **Clamp to ground** in [Settings](#kml-file-settings): when it is off, markers use the last reported position. |
| I can't find where to click for Google Earth import. | Open Google Earth Web → **Projects** → **Import KML file**. |

### Geofence problems

| What you see | What to do |
|--------------|------------|
| *"Enter a name for the geofence."* | Fill in **Name**. |
| *"A geofence needs at least 3 vertices."* | Add more points. |
| *"Line 2: expected "latitude, longitude"."* / *"…must be numbers."* / *"…latitude must be between -90 and 90."* | Fix that line in the paste box. |
| **Name already used** | Choose a different name. |
| **Could not import KML:** *"The KML file is empty."*, *"The selected file is not valid XML…"*, *"No coordinates were found in the KML file."*, *"A geofence needs at least 3 distinct coordinates in the KML file."* | The chosen file isn't a usable KML. Pick a KML with a polygon, a path, or at least three point placemarks. |
| The geofence I selected on the Database page says it was deleted. | Choose another, or recreate it. |

### Manage / backup problems

| What you see | What to do |
|--------------|------------|
| **No databases found** (Restore) | The zip does not contain `compasstracker.db` or `archive1.db`–`archive10.db`. Choose a backup made with **Create Backup**. |
| After restoring, my geofences or archive names are missing. | Backups hold radiosonde rows only. Re-create geofences (or re-import them from a KML you exported) and re-enter archive names. |
| **Operation failed**, **Restore failed**, **Merge failed**, etc. | Read the detail in the banner. Close other programs that may have the files open, and try again. |
| **Settings → Software version mismatch** | The settings file was saved by a different version. **Import anyway** applies what it can; unrecognized entries are skipped and counted. |

### The app won't start or closes unexpectedly

1. Restart the app. If it still fails, restart Windows and try again.
2. Open the data folder (`%LOCALAPPDATA%\CompassTrackerExplorer\`). If a file named **`crash.log`** exists, it holds technical details (time, app version, Windows version, and the error).
3. E-mail **support@invisiblemountainllc.com** with a description of what you were doing and attach `crash.log`.
4. If you suspect the settings, try [resetting them](#resetting-the-apps-settings). If `settings.json` is damaged, the app falls back to its defaults.

### Still stuck?

Send your question, the exact message you saw, and the app version (**About ...**) to **support@invisiblemountainllc.com**.

---

## 7. Appendix: Reference Tables & Glossary

### CSV export columns (and import columns)

`RadiosondeID, Recovery, Lat, Lon, Alt, TimeReceived, LOS_Lat, LOS_Lon, LOS_Alt, Vel_H, Vel_V, Type, RecoveredBy, Notes, Favorites, MarkDelete`

### Settings CSV format

A two-column file (`name,value`). The first row is `Software version,<version>`. Distance and altitude settings are written with the unit in the name (for example `ReferenceRadiusKilometers` or `ReferenceRadiusMiles`) so the file imports correctly regardless of the unit chosen at import time. Unknown names and values that can't be read are skipped and counted.

### Wildcards for the Sonde ID pattern

| Symbol | Matches |
|--------|---------|
| `*` | Any number of characters (including none) |
| `?` | Exactly one character |
| `#` | Exactly one digit (0–9) |

Examples: `Y05*` (anything starting with Y05), `S#######` (S followed by exactly seven digits), `??1*`.

### Glossary

- **Alias:** a friendly name you give an archive database.
- **Append:** add rows without wiping what is already there.
- **Archive:** one of ten extra databases for organizing rows.
- **Clamp to ground:** a KML option that makes markers and shapes follow the terrain.
- **Compact:** shrink a database file by removing unused space.
- **Fence in / Fence out:** keep rows inside / outside a geofence.
- **Geofence:** a named polygon used as a filter.
- **Hot spot:** the smallest circle that encloses a number of landing points.
- **KML:** a map file format that Google Earth can import.
- **LOS:** the radiosonde's last reported position.
- **Overwrite:** wipe the destination and replace it with new rows (cannot be undone).
- **Reference position:** your home location, used to measure distances.
- **WGS 84:** the standard latitude/longitude system used by GPS and Google Earth.

---

*CompassTrackerExplorer is released under the MIT License. © 2026 Invisible Mountain LLC.*
