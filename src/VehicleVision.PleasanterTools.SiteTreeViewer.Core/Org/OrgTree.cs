namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Org;

/// <summary>
/// 組織・グループ・利用者のツリー（Issue #96）。画面・DB から分けた純粋な関数。定義は <c>_documents/組織・グループ・利用者のツリー.md</c>。
/// 組織に階層は無い（テナント → 組織 → 利用者）。グループは <c>GroupChildren</c> の親子で描き、評価の時に展開されない
/// （<c>ChildGroup = true</c> の複製の行）は、直接の構成員と分けて示す。循環があっても、1 段ずつ開くので、無限に展開しない。
/// </summary>
public sealed class OrgTree
{
    /// <summary>1 つの一覧に出す行数の上限（超えた分は、合計だけを返す）。</summary>
    public const int Limit = 500;

    public const string KindDept = "dept";
    public const string KindNone = "none";
    public const string KindMissing = "missing";

    private readonly OrgData _data;
    private readonly Dictionary<int, DeptInfo> _depts;
    private readonly Dictionary<int, GroupInfo> _groups;
    private readonly Dictionary<int, UserInfo> _users;
    private readonly ILookup<int, GroupMemberRow> _membersByGroup;
    private readonly ILookup<int, int> _childrenOf;
    private readonly ILookup<int, int> _parentsOf;
    private readonly ILookup<int, UserInfo> _usersByDept;
    private readonly HashSet<int> _cyclic;

    public OrgTree(OrgData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        _depts = data.Depts.GroupBy(d => d.DeptId).ToDictionary(g => g.Key, g => g.First());
        _groups = data.Groups.GroupBy(g => g.GroupId).ToDictionary(g => g.Key, g => g.First());
        _users = data.Users.GroupBy(u => u.UserId).ToDictionary(g => g.Key, g => g.First());
        _membersByGroup = data.Members.ToLookup(m => m.GroupId);
        var edges = data.GroupChildren.Where(c => _groups.ContainsKey(c.GroupId)).Distinct().ToList();
        _childrenOf = edges.ToLookup(c => c.GroupId, c => c.ChildId);
        _parentsOf = edges.ToLookup(c => c.ChildId, c => c.GroupId);
        _usersByDept = data.Users.ToLookup(u => u.DeptId);
        _cyclic = FindCyclic();
    }

    // ---- 組織 ----------------------------------------------------------------

    /// <summary>テナント → 組織の 1 段目。名前順。所属なし・所属の組織が見つからない、は、利用者がいるときだけ最後に付ける。</summary>
    public DeptTree Depts()
    {
        var nodes = new List<DeptNode>();
        foreach (var dept in _data.Depts.OrderBy(d => d.DeptName, StringComparer.CurrentCulture).ThenBy(d => d.DeptId))
        {
            var users = _usersByDept[dept.DeptId].ToList();
            nodes.Add(new DeptNode(KindDept, dept.DeptId, dept.DeptName, dept.DeptCode, dept.Disabled, users.Count, users.Count(u => !u.Disabled)));
        }

        var none = _usersByDept[0].ToList();
        if (none.Count > 0)
        {
            nodes.Add(new DeptNode(KindNone, 0, string.Empty, null, false, none.Count, none.Count(u => !u.Disabled)));
        }

        var missing = _data.Users.Where(u => u.DeptId != 0 && !_depts.ContainsKey(u.DeptId)).ToList();
        if (missing.Count > 0)
        {
            nodes.Add(new DeptNode(KindMissing, -1, string.Empty, null, false, missing.Count, missing.Count(u => !u.Disabled)));
        }

        var notes = new List<string> { "Pleasanter の組織に階層は無い（テナントの直下に、組織が並ぶ）" };
        return new DeptTree(nodes, _data.Depts.Count, _data.Users.Count, notes);
    }

    /// <summary>組織の下の利用者。<paramref name="id"/> は組織の ID、<c>0</c> は所属なし、<c>-1</c> は所属の組織が見つからない。</summary>
    public DeptUsers UsersOfDept(int id)
    {
        IEnumerable<UserInfo> found = id switch
        {
            0 => _usersByDept[0],
            -1 => _data.Users.Where(u => u.DeptId != 0 && !_depts.ContainsKey(u.DeptId)),
            _ => _depts.ContainsKey(id)
                ? _usersByDept[id]
                : throw new ArgumentException("The department was not found."),
        };
        var ordered = found.OrderBy(u => u.Name, StringComparer.CurrentCulture).ThenBy(u => u.UserId).ToList();
        var kind = id switch { 0 => KindNone, -1 => KindMissing, _ => KindDept };
        return new DeptUsers(kind, id, [.. ordered.Take(Limit).Select(u => new OrgUser(u.UserId, u.Name, u.LoginId, u.Disabled))], ordered.Count);
    }

    // ---- グループ ------------------------------------------------------------

    /// <summary>テナント → グループの 1 段目。親のないグループと、循環のためにどこからも辿れないグループ。</summary>
    public GroupTree Groups()
    {
        var roots = _data.Groups.Where(g => !_parentsOf[g.GroupId].Any()).Select(g => g.GroupId).ToList();
        var reached = new HashSet<int>();
        foreach (var root in roots)
        {
            Reach(root, reached);
        }

        // 循環に入っているグループは、親があっても、親の側からしか辿れないと、どこにも出ない。辿れないものを、ここで 1 段目に足す
        var detached = new List<int>();
        foreach (var id in _data.Groups.OrderBy(g => g.GroupId).Select(g => g.GroupId).OrderBy(id => _cyclic.Contains(id) ? 0 : 1))
        {
            if (reached.Contains(id))
            {
                continue;
            }

            detached.Add(id);
            Reach(id, reached);
        }

        var notes = new List<string>();
        if (_cyclic.Count > 0)
        {
            notes.Add($"グループの入れ子に循環がある（{_cyclic.Count} 件）。循環の途中では、同じグループをもう一度開かない");
        }

        var nodes = roots.Concat(detached).Select(Node)
            .OrderBy(n => n.Name, StringComparer.CurrentCulture).ThenBy(n => n.GroupId).ToList();
        return new GroupTree(nodes, _data.Groups.Count, notes);
    }

    private void Reach(int start, HashSet<int> reached)
    {
        var stack = new Stack<int>();
        stack.Push(start);
        while (stack.Count > 0)
        {
            var id = stack.Pop();
            if (!reached.Add(id))
            {
                continue;
            }

            foreach (var child in _childrenOf[id])
            {
                stack.Push(child);
            }
        }
    }

    /// <summary>グループを 1 段だけ開く。直接の構成員・入れ子の子グループ・入れ子から複製された行を分けて返す。</summary>
    public GroupExpansion ExpandGroup(int groupId)
    {
        if (!_groups.ContainsKey(groupId))
        {
            throw new ArgumentException("The group was not found.");
        }

        var rows = _membersByGroup[groupId].ToList();
        var direct = rows.Where(r => !r.ChildGroup).ToList();
        var copies = rows.Where(r => r.ChildGroup).ToList();
        var (users, usersTotal) = UsersOf(direct);
        var (depts, deptsTotal) = DeptsOf(direct);
        var (copyUsers, copyUsersTotal) = UsersOf(copies);
        var (copyDepts, copyDeptsTotal) = DeptsOf(copies);
        var children = _childrenOf[groupId].Distinct().Select(Node)
            .OrderBy(n => n.Name, StringComparer.CurrentCulture).ThenBy(n => n.GroupId).ToList();
        return new GroupExpansion(
            Node(groupId),
            users,
            usersTotal,
            depts,
            deptsTotal,
            [.. children.Take(Limit)],
            children.Count,
            copyUsers,
            copyUsersTotal,
            copyDepts,
            copyDeptsTotal);
    }

    private (IReadOnlyList<GroupUserMember> Items, int Total) UsersOf(List<GroupMemberRow> rows)
    {
        var items = rows.Where(r => r.UserId != 0).GroupBy(r => r.UserId).Select(g =>
        {
            var admin = g.Any(r => r.Admin);
            if (_users.TryGetValue(g.Key, out var user))
            {
                var deptName = user.DeptId != 0 && _depts.TryGetValue(user.DeptId, out var dept) ? dept.DeptName : string.Empty;
                return new GroupUserMember(user.UserId, user.Name, user.LoginId, user.Disabled, deptName, admin, false);
            }

            return new GroupUserMember(g.Key, string.Empty, string.Empty, false, string.Empty, admin, true);
        }).OrderBy(m => m.Missing).ThenBy(m => m.Name, StringComparer.CurrentCulture).ThenBy(m => m.UserId).ToList();
        return ([.. items.Take(Limit)], items.Count);
    }

    private (IReadOnlyList<GroupDeptMember> Items, int Total) DeptsOf(List<GroupMemberRow> rows)
    {
        var items = rows.Where(r => r.DeptId != 0).GroupBy(r => r.DeptId).Select(g =>
        {
            var admin = g.Any(r => r.Admin);
            return _depts.TryGetValue(g.Key, out var dept)
                ? new GroupDeptMember(dept.DeptId, dept.DeptName, dept.Disabled, admin, false, _usersByDept[dept.DeptId].Count())
                : new GroupDeptMember(g.Key, string.Empty, false, admin, true, 0);
        }).OrderBy(m => m.Missing).ThenBy(m => m.Name, StringComparer.CurrentCulture).ThenBy(m => m.DeptId).ToList();
        return ([.. items.Take(Limit)], items.Count);
    }

    private GroupNode Node(int groupId)
    {
        if (!_groups.TryGetValue(groupId, out var group))
        {
            return new GroupNode(groupId, string.Empty, false, 0, 0, 0, 0, 0, 0, 0, false, 0, false, true);
        }

        var rows = _membersByGroup[groupId].ToList();
        var direct = rows.Where(r => !r.ChildGroup).ToList();
        var (nestedGroups, nestedUsers, nestedPairs) = Nested(groupId);
        var storedCopies = rows.Where(r => r.ChildGroup).Select(r => (r.DeptId, r.UserId)).ToHashSet();
        return new GroupNode(
            groupId,
            group.GroupName,
            group.Disabled,
            direct.Where(r => r.UserId != 0).Select(r => r.UserId).Distinct().Count(),
            direct.Where(r => r.DeptId != 0).Select(r => r.DeptId).Distinct().Count(),
            _childrenOf[groupId].Distinct().Count(),
            _parentsOf[groupId].Distinct().Count(),
            rows.Count(r => r.ChildGroup),
            nestedGroups,
            nestedUsers,
            !storedCopies.SetEquals(nestedPairs),
            direct.Count(r => r.Admin),
            _cyclic.Contains(groupId),
            false);
    }

    /// <summary>
    /// 入れ子の子孫（Pleasanter の <c>RefreshAllChildMembers</c> と同じ規則）。無効なグループは、辿らず、構成員も渡さない。
    /// 戻り値は、子孫のグループの数・入れ子を含む構成員の利用者の数（組織は有効な利用者に展開し、重複は 1 人）・複製されるはずの (DeptId, UserId) の組。
    /// </summary>
    private (int Groups, int Users, HashSet<(int DeptId, int UserId)> Pairs) Nested(int groupId)
    {
        var pairs = new HashSet<(int, int)>();
        var seen = new HashSet<int>();
        var stack = new Stack<int>();
        if (_groups.TryGetValue(groupId, out var self) && !self.Disabled)
        {
            foreach (var child in _childrenOf[groupId])
            {
                stack.Push(child);
            }
        }

        while (stack.Count > 0)
        {
            var id = stack.Pop();
            if (!_groups.TryGetValue(id, out var group) || group.Disabled || !seen.Add(id))
            {
                continue;
            }

            foreach (var row in _membersByGroup[id].Where(r => !r.ChildGroup))
            {
                pairs.Add((row.DeptId, row.UserId));
            }

            foreach (var child in _childrenOf[id])
            {
                stack.Push(child);
            }
        }

        var users = new HashSet<int>(_membersByGroup[groupId].Where(r => !r.ChildGroup && r.UserId != 0).Select(r => r.UserId));
        var depts = new HashSet<int>(_membersByGroup[groupId].Where(r => !r.ChildGroup && r.DeptId != 0).Select(r => r.DeptId));
        foreach (var (deptId, userId) in pairs)
        {
            if (userId != 0)
            {
                users.Add(userId);
            }

            if (deptId != 0)
            {
                depts.Add(deptId);
            }
        }

        foreach (var deptId in depts.Where(d => _depts.TryGetValue(d, out var dept) && !dept.Disabled))
        {
            foreach (var user in _usersByDept[deptId].Where(u => !u.Disabled))
            {
                users.Add(user.UserId);
            }
        }

        return (seen.Count, users.Count, pairs);
    }

    /// <summary>入れ子の循環に入っているグループ（自分の子孫に、自分がいる）。</summary>
    private HashSet<int> FindCyclic()
    {
        var cyclic = new HashSet<int>();
        foreach (var group in _data.Groups)
        {
            if (!_childrenOf[group.GroupId].Any() || !_parentsOf[group.GroupId].Any())
            {
                continue;
            }

            var seen = new HashSet<int>();
            var stack = new Stack<int>(_childrenOf[group.GroupId]);
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                if (id == group.GroupId)
                {
                    cyclic.Add(group.GroupId);
                    break;
                }

                if (!seen.Add(id))
                {
                    continue;
                }

                foreach (var child in _childrenOf[id])
                {
                    stack.Push(child);
                }
            }
        }

        return cyclic;
    }

    // ---- 詳細 ----------------------------------------------------------------

    /// <summary>詳細欄。<paramref name="type"/> は <c>dept</c>・<c>group</c>・<c>user</c>（<c>dept</c> の ID が <c>0</c>・<c>-1</c> は、所属なし・所属の組織が見つからない）。</summary>
    public OrgDetail Detail(string type, int id)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type switch
        {
            "dept" => DeptDetail(id),
            "group" => GroupDetail(id),
            "user" => UserDetail(id),
            _ => throw new ArgumentException("The type must be dept, group or user."),
        };
    }

    private OrgDetail DeptDetail(int id)
    {
        if (id == 0 || id == -1)
        {
            var users = UsersOfDept(id);
            var all = id == 0 ? _usersByDept[0].ToList() : _data.Users.Where(u => u.DeptId != 0 && !_depts.ContainsKey(u.DeptId)).ToList();
            var notes = id == 0
                ? new List<string> { "組織に所属していない利用者（組織の権限は、効かない）" }
                : new List<string> { "所属の組織が見つからない（別のテナントか削除済み）利用者" };
            return new OrgDetail(id == 0 ? KindNone : KindMissing, id, string.Empty, false, null, null, null, users.Total, all.Count(u => !u.Disabled), null, [], [], 0, notes);
        }

        if (!_depts.TryGetValue(id, out var dept))
        {
            throw new ArgumentException("The department was not found.");
        }

        var members = _usersByDept[id].ToList();
        var detailNotes = new List<string> { "組織に階層は無い（親の組織の権限は、この組織に効かない）" };
        if (dept.Disabled)
        {
            detailNotes.Add("無効な組織。権限の行・組織が構成員のグループは、効かない");
        }

        return new OrgDetail(KindDept, id, dept.DeptName, dept.Disabled, dept.DeptCode, null, null, members.Count, members.Count(u => !u.Disabled), null, [], Memberships(r => r.DeptId == id), PermissionSites(p => p.DeptId == id), detailNotes);
    }

    private OrgDetail GroupDetail(int id)
    {
        if (!_groups.TryGetValue(id, out var group))
        {
            throw new ArgumentException("The group was not found.");
        }

        var node = Node(id);
        var parents = _parentsOf[id].Distinct().Where(_groups.ContainsKey).Select(p => _groups[p].GroupName)
            .OrderBy(n => n, StringComparer.CurrentCulture).ToList();
        var notes = new List<string>
        {
            "「管理者」は、グループを編集できる権限だけで、サイトの権限には効かない",
            "入れ子から複製された行（Pleasanter が保存した、親グループの構成員の複製）は、直接の構成員と分けて示す",
            "「入れ子を含む構成員」は、子孫のグループ（有効なものだけ）の構成員を足し、組織は有効な利用者に展開し、複数の経路で届く利用者は 1 人と数える",
        };
        if (node.CopiesStale)
        {
            notes.Add("保存された複製の行が、入れ子の定義から求めた構成員と食い違っている（Pleasanter が再計算していない可能性）");
        }
        if (group.Disabled)
        {
            notes.Add("無効なグループ。権限の行は効かず、入れ子の複製の元にもならない");
        }

        if (node.InCycle)
        {
            notes.Add("入れ子の循環に入っている");
        }

        return new OrgDetail("group", id, group.GroupName, group.Disabled, null, null, null, null, null, node, parents, [], PermissionSites(p => p.GroupId == id), notes);
    }

    private OrgDetail UserDetail(int id)
    {
        if (!_users.TryGetValue(id, out var user))
        {
            throw new ArgumentException("The user was not found.");
        }

        var deptName = user.DeptId != 0 && _depts.TryGetValue(user.DeptId, out var dept) ? dept.DeptName : string.Empty;
        var notes = new List<string>();
        if (user.Disabled)
        {
            notes.Add("無効な利用者（ログインできない）");
        }

        return new OrgDetail("user", id, user.Name, user.Disabled, null, user.LoginId, deptName, null, null, null, [], Memberships(r => r.UserId == id), PermissionSites(p => p.UserId == id), notes);
    }

    /// <summary>直接の構成員として属するグループ（複製の行は含めない）。</summary>
    private List<OrgMembership> Memberships(Func<GroupMemberRow, bool> match) =>
        _data.Members.Where(r => !r.ChildGroup && match(r) && _groups.ContainsKey(r.GroupId))
            .GroupBy(r => r.GroupId)
            .Select(g => new OrgMembership(g.Key, _groups[g.Key].GroupName, _groups[g.Key].Disabled, g.Any(r => r.Admin)))
            .OrderBy(m => m.Name, StringComparer.CurrentCulture).ThenBy(m => m.GroupId).ToList();

    private int PermissionSites(Func<PermissionRow, bool> match) =>
        _data.Permissions.Where(match).Select(p => p.ReferenceId).Distinct().Count();
}
