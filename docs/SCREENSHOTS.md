[LocDex home](../README.md) · [Feature guide](FEATURES.md) · [How it works](ARCHITECTURE.md)

# A tour of LocDex

These screenshots show the Windows interface in LocDex v0.22.0. The projects, conversations, model activity and voice input are simulated. Open any image to see it at full size.

## 1. Choose a library

Use the dropdown at the top left. **LocDex Chat** holds everyday conversations and **LocDex Code** groups work by project. The four history entries let you browse previous conversations without merging them into your local chats.

![LocDex Chat showing a walking itinerary with the library dropdown open and four history refresh buttons](screenshots/libraries.png)

## 2. Pick up a decision from Codex

In this example, the Trail Atlas team decided how to handle interrupted map downloads. Open **Codex history**, select the conversation and choose **Continue in Code**. Drag across the message numbers or type a custom range. The highlighted messages 3–6 are the four that will be copied. To discuss them without project tools, choose **Continue in LocDex Chat**.

![Codex history with messages 3 through 6 highlighted, the custom range fields filled in and Copy to Code available](screenshots/history.png)

## 3. Follow the work in Code

After confirming your project folder, ask the local model to work on the decision. Open **Summary** at the top right to follow progress. Here you can see the reviewer's status and inspect two output files. The approval menu sits beneath the composer.

![LocDex Code with a pinned Trail Atlas project, download behaviour discussion and Summary listing a completed review and two files](screenshots/code.png)

## 4. Open a tool beside the chat

Choose **Show tabs** or press **Ctrl+T**. Start a side chat, launch Windows Terminal, draft a page or browse files. The suggested files in this example are the two outputs from the previous step.

![New tab panel with a file or URL search field, Side chat, Terminal, Page, Files and two suggested files](screenshots/tabs.png)

## 5. Preview a voice

In **Settings → Voice**, open **Conversation voice**. Press the play button beside any of the eight Kokoro voices to hear a sample. Select the name to use it for replies.

![Voice settings showing the British and American voice choices and a separate sample button for each](screenshots/voices.png)

## 6. Talk or dictate

Use the waveform button in the composer to start a spoken conversation. The orb responds while you speak. The three controls below it mute playback, mute the microphone and end the conversation. Return to the chat to read the exchange.

For an editable draft instead, use the microphone button in the composer or press **Ctrl+Shift+D**. [Learn how speech recognition and playback work](ARCHITECTURE.md#the-voice-pipeline).

![LocDex voice conversation with a blue and violet listening orb, speaker and microphone buttons and a red end button](screenshots/voice.png)
