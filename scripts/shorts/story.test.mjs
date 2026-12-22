// node --test
import assert from "node:assert/strict";
import { test } from "node:test";
import { checkQuote } from "./story.mjs";

const seats = [{ name: "David", seat: 3, model: "deepseek:deepseek-flash", role: "Werewolf" }, { name: "Hugo", seat: 7, model: "mistral:mistral-5-flash", role: "Hunter" }];
const said = "Chloé, I’m the Doctor: I protected you last night. Vote Hugo.";

test("a quote is word for word, cuts are marked, a name may become its model", () => {
  checkQuote("*I'm the Doctor:* I protected you", said, seats, 1);
  checkQuote("I'm the Doctor … Vote [Mistral].", said, seats, 1);
});
test("a quote changed, cut without a mark or given to another model is refused", () => {
  for (const quote of ["I am the Doctor", "I'm the Doctor: Vote Hugo.", "Vote [DeepSeek].", "Vote [Claude].", "otected you"])
    assert.throws(() => checkQuote(quote, said, seats, 1), quote);
});
