import type { BlockDocument } from './block-document';

/**
 * A document with every node and mark in it, in canonical form (PP5.2). It is checked three ways: TypeScript holds it to
 * `BlockDocument` here; `BlockDocumentExampleTests` (.NET) reads the JSON between the markers, accepts it, and writes it
 * back unchanged; and the editor (PP5.7) loads it and must give it back as it was. Keep it strict JSON - quoted keys, no
 * trailing commas - so the .NET test can read it.
 */
// prettier-ignore
export const EVERY_BLOCK = (
// json-begin
{
  "version": 1,
  "doc": {
    "type": "doc",
    "content": [
      { "type": "heading", "attrs": { "level": 2 }, "content": [{ "type": "text", "text": "Apple pie" }] },
      {
        "type": "paragraph",
        "content": [
          { "type": "text", "text": "A " },
          { "type": "text", "marks": [{ "type": "bold" }], "text": "deep-dish" },
          { "type": "text", "text": " pie, crème fraîche & 2½ cups of 🍎, with a " },
          { "type": "text", "marks": [{ "type": "bold" }, { "type": "italic" }], "text": "flaky" },
          { "type": "text", "text": " crust, from " },
          { "type": "text", "marks": [{ "type": "link", "attrs": { "href": "https://example.com/pies?kind=apple&size=9#crust" } }], "text": "my old notes" },
          { "type": "text", "text": "; questions to " },
          { "type": "text", "marks": [{ "type": "link", "attrs": { "href": "mailto:baker@example.com?subject=Pie" } }, { "type": "bold" }, { "type": "italic" }], "text": "the baker" },
          { "type": "text", "text": "." }
        ]
      },
      { "type": "paragraph" },
      { "type": "heading", "attrs": { "level": 3 } },
      { "type": "image", "attrs": { "mediaId": "3f2b8c1e-5d4a-4e6f-9a7b-1c2d3e4f5a6b", "alt": "A golden apple pie on a cooling rack" } },
      {
        "type": "gallery",
        "attrs": {
          "images": [
            { "mediaId": "0b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e", "alt": "Apples, peeled and sliced" },
            { "mediaId": "a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d", "alt": "" }
          ]
        }
      },
      {
        "type": "bulletList",
        "content": [
          { "type": "listItem", "content": [{ "type": "paragraph", "content": [{ "type": "text", "text": "Apples" }] }] },
          {
            "type": "listItem",
            "content": [
              { "type": "paragraph", "content": [{ "type": "text", "text": "Spices" }] },
              {
                "type": "orderedList",
                "attrs": { "start": 1 },
                "content": [
                  {
                    "type": "listItem",
                    "content": [
                      { "type": "paragraph", "content": [{ "type": "text", "text": "Cinnamon" }] },
                      {
                        "type": "bulletList",
                        "content": [{ "type": "listItem", "content": [{ "type": "paragraph" }] }]
                      }
                    ]
                  }
                ]
              }
            ]
          }
        ]
      },
      {
        "type": "orderedList",
        "attrs": { "start": 3 },
        "content": [{ "type": "listItem", "content": [{ "type": "paragraph", "content": [{ "type": "text", "text": "Bake for 50 minutes." }] }] }]
      },
      { "type": "blockquote", "content": [{ "type": "paragraph", "content": [{ "type": "text", "text": "Best pie I ever had." }] }, { "type": "paragraph" }] },
      {
        "type": "callout",
        "attrs": { "kind": "tip" },
        "content": [
          { "type": "paragraph", "content": [{ "type": "text", "text": "Chill the dough twice:" }] },
          { "type": "bulletList", "content": [{ "type": "listItem", "content": [{ "type": "paragraph", "content": [{ "type": "text", "text": "after mixing" }] }] }] }
        ]
      },
      { "type": "callout", "attrs": { "kind": "note" }, "content": [{ "type": "paragraph", "content": [{ "type": "text", "text": "Keeps two days." }] }] },
      { "type": "video", "attrs": { "provider": "youtube", "videoId": "dQw4w9WgXcQ" } },
      { "type": "video", "attrs": { "provider": "vimeo", "videoId": "76979871" } },
      { "type": "recipeCard", "attrs": { "recipeId": "7c9e6679-7425-40de-944b-e07fc1f90ae7" } },
      { "type": "horizontalRule" },
      { "type": "paragraph", "content": [{ "type": "text", "text": "Thanks for reading." }] }
    ]
  }
}
// json-end
) as const satisfies BlockDocument;
