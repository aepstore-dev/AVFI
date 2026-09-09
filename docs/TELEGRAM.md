# Telegram rich message

`telegram-post.html` is the authored rich-message body, including headings, inline comparison media and a download button. `telegram-rich-message.json` contains the matching `rich_message` payload for Bot API `sendRichMessage`; add the destination `chat_id` when publishing. No bot token or destination is stored here. The message has not been sent automatically.

The media object references the comparison image in this repository. The HTML refers to its `comparison` ID. This is the new rich-message API, not legacy `sendMessage` with `parse_mode=HTML`. Use a current Telegram client to preview before publishing.

Schema: https://core.telegram.org/bots/api#inputrichmessage and https://core.telegram.org/bots/api#sendrichmessage (checked September 2026).
