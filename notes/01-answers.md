# Stage 1: my answers

Write your own answers under each question. A few sentences each is enough.

## 1. The baseline

What is the attack rate, and what accuracy does "always say normal" get? If a model later reports
70% accuracy on this data, is that good?

_Your answer:_

## 2. The PUT method

What attack rate did you get for PUT? Should the model be allowed to use the method as a feature?
What would it do to a real application that uses PUT for normal updates?

_Your answer:_

## 3. Duplicates

What share of rows are duplicates? If you split the rows at random into 80% training and 20%
test, what goes wrong with the test score?

_Your answer:_

## 4. The rows we threw away

In your own words: why would a model trained on the whole 625,904-row file score very high and
still be useless?

_Your answer:_

## 5. One more thing to look at

231 attack rows have a path that does not start with "/" (for example `.bak`). Open
`data/requests.csv`, find a few, and guess what the attacker was trying to do.

_Your answer:_
