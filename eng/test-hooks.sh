#!/usr/bin/env bash
eng=$(cd "$(dirname "$0")" && pwd)
repo=$(mktemp -d)
trap 'rm -rf "$repo"' EXIT
export GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1
export GIT_AUTHOR_NAME=test GIT_AUTHOR_EMAIL=test@localhost
export GIT_COMMITTER_NAME=test GIT_COMMITTER_EMAIL=test@localhost
unset GIT_DIR GIT_WORK_TREE GIT_INDEX_FILE GIT_EDITOR

dash=$(printf '\342\200\224')
failures=0

expect() {
    local wanted=$1 name=$2 got=accepted
    shift 2
    "$@" >"$repo/.git/last" 2>&1 || got=refused
    [ "$got" = "$wanted" ] && return
    echo "$name: expected $wanted, was $got"
    cat "$repo/.git/last"
    failures=$((failures + 1))
}

commit() { git commit -q --allow-empty "$@"; }

edited() {
    printf '%b' "$1" >"$repo/.git/edited"
    GIT_EDITOR="cp '$repo/.git/edited'" git commit -q --allow-empty
}

cd "$repo" || exit 1
git init -q -b main .
printf '#!/bin/sh\n' >.git/hooks/post-commit
chmod +x .git/hooks/post-commit

expect accepted "install" sh "$eng/install-hooks.sh" "$repo"
expect accepted "install twice" sh "$eng/install-hooks.sh" "$repo"
expect accepted "other hooks kept" grep -qx '#!/bin/sh' .git/hooks/post-commit

expect accepted "conventional" commit -m "fix: one line"
expect accepted "scope and breaking" commit -m "feat(ui)!: one line"
expect accepted "editor template comments" edited "docs: one line\n\n# Please enter $dash\n"
expect refused "two lines" commit -m "fix: one" -m "body"
expect refused "two lines from the editor" edited "fix: one\n\nbody\n"
expect refused "body starting with #" commit -m "fix: one" -m "# body"
expect refused "not conventional" commit -m "Fixed it"
expect refused "empty subject" commit -m "fix: "
expect refused "em dash in message" commit -m "fix: one $dash two"
expect refused "co-author" commit -m "fix: one Co-Authored-By: x"
expect refused "co-author trailer" commit -m "fix: one" -m "co-authored-by: x <x@localhost>"

echo "old $dash line" >file
git add file
expect refused "em dash added" commit -m "chore: add"
git commit -q --no-verify -m "chore: add"
echo "new line" >>file
git add file
expect accepted "em dash only in context" commit -m "chore: append"
echo "new line" >file
git add file
expect accepted "em dash removed" commit -m "chore: remove"
echo "++ $dash" >>file
git add file
expect refused "em dash in a line that looks like a header" commit -m "chore: header"
git reset -q --hard

git switch -qc topic
commit -m "feat: on a branch"
git switch -q main
expect refused "merge with default message" git merge -q --no-ff topic
git merge --abort
expect refused "merge with co-author" git merge -q --no-ff topic -m "merge: topic" -m "Co-Authored-By: x"
git merge --abort
expect refused "merge with em dash" git merge -q --no-ff topic -m "merge: topic" -m "a $dash b"
git merge --abort
expect accepted "merge with a body" git merge -q --no-ff topic -m "merge: topic" -m "body"

git switch -qc conflicting
echo "theirs $dash" >file
git add file
git commit -q --no-verify -m "chore: theirs"
git switch -q main
echo "ours" >file
git add file
git commit -q -m "chore: ours"
git merge -q --no-ff conflicting >/dev/null 2>&1
printf 'theirs %s\nours\n' "$dash" >file
git add file
expect accepted "conclude a conflicted merge" git commit -q -m "merge: conflicting"

rm .git/hooks/commit-msg
printf '#!/bin/sh\nexit 0\n' >.git/hooks/pre-commit
expect refused "install over a foreign hook" sh "$eng/install-hooks.sh" "$repo"
expect refused "nothing installed beside a foreign hook" test -e .git/hooks/commit-msg

exit $((failures > 0))
