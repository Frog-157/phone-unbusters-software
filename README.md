# Phone Unbusters

A local Windows ticket desk for small businesses. Each approved ticket is a column. Your form controls the rows, the review screen, and the questions sent to your chosen AI service.

## Run the Windows build

Download **Phone-Unbusters-Windows.zip** from the **downloads** folder in this repository and extract both files. Double-click **PhoneUnbusters.exe** to run it directly, or run **install.cmd** to install it for your Windows user and add a Start menu shortcut. Close the app before installing an update.

Target: Windows 10 22H2 or Windows 11, with .NET Framework 4.8 and the Windows SQLite library. The build is unsigned. It runs without an administrator account, a server, or a separately installed database. Each Windows user gets a separate database under `%LOCALAPPDATA%\Phone Unbusters\tickets.sqlite3`. Updates reuse that database.

## First ticket

1. Select **Design form**. Add, remove or reorder fields. Set each label, input format and optional extraction question. Save the form. Text, long text, number, date and yes/no fields support blank values.
2. Under **Active tickets**, choose **New ticket** to enter details manually. **Save draft** keeps a work in progress in **Inbox & drafts**. **Approve ticket** adds it to the active table.
3. Select a cell in a ticket column to edit, close or delete that ticket. Find closed records in **Closed library** by client name, any saved answer, or exact ticket number. The active table and library page through 30 tickets at a time.
4. Changing the form updates table rows and future drafts. Existing tickets retain their original field IDs, format and answers. Removed fields still appear on pages containing tickets that used them.

## Optional transcript inbox

Create a dedicated folder using Windows or OneDrive. For OneDrive, sign in yourself and mark the folder **Always keep on this device**. Give the phone user upload access through OneDrive. In **Settings**, choose the synced folder. **Open folder** opens it in Explorer so you can manage files and sharing yourself.

The first connection records fingerprints of existing text files. While the app is open, it scans every four seconds and waits for a stable file across two scans. New arrivals while the app is closed are detected on restart. Each new transcript enters the queue once, even if renamed. Reconnecting a different folder establishes a new baseline. **Import .txt** can import a file skipped during that baseline. The inbox is read-only from the app's perspective. Use nonempty UTF-8 or BOM-marked text files up to 2 MiB.

## Optional AI

In **Settings**, enter your own API key and model, then choose **Save AI settings**. The default endpoint is OpenAI Chat Completions. A compatible local server can be selected by entering its full chat completions URL and model name. Local servers must support JSON object responses. The saved key is protected for the current Windows user with DPAPI.

Select a queued transcript and choose **Prepare AI draft**. This explicitly sends the transcript and the current ordered field list in one request. The app checks a JSON object containing an `answers` array of strings or nulls. The form length must match. Review the result before approving. There are no automatic AI retries. If processing is interrupted, you can review manually or explicitly retry. No account or API key is needed for manual tickets.

## Backup and build

Use **Settings > Back up database** to save a SQLite snapshot. **Restore backup** replaces local ticket data, the form and the import history in a transaction. The destination PC keeps its own folder, model, endpoint and API key. The backup contains transcripts and ticket information.

Run `powershell -ExecutionPolicy Bypass -File .\build.ps1` from the source folder to build the executable and ZIP under `dist`. Run `.\test.ps1` in PowerShell to exercise the database, form snapshots, native controls, duplicate imports, and a loopback AI provider using fictional data.

